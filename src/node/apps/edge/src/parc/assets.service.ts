import { randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { revokeInstallation } from '../admin/admin.service';
import { changeIncidentState } from '../alerts/incidents';
import { presenceOf } from '../alerts/presence';
import { audit } from '../audit/audit';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import type { Queryable } from '../database/database';
import { nextAssetNumber } from '../enrollment/enrollment.service';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import { type OrganizationScope, checkRevision, isUuid, requireActive } from './scope';

/** Cycle de vie d'un poste (ADR 0016, O6). */
export type Lifecycle = 'inService' | 'inStock' | 'maintenance' | 'retired';

const LIFECYCLES: readonly Lifecycle[] = ['inService', 'inStock', 'maintenance', 'retired'];
const ACCENTS_FROM = 'àâäáãåçéèêëíìîïñóòôöõúùûüýÿœæ';
const ACCENTS_TO = 'aaaaaaceeeeiiiinooooouuuuyyoa';

/** Poste au format du contrat (Asset). */
export interface AssetBody {
  id: string;
  assetNumber: string;
  name: string;
  groupId?: string;
  revision: number;
  agent: string;
  health: 'normal' | 'warning' | 'critical' | 'unknown';
  lastSeenAt?: string;
  maintenance: boolean;
  organizationId: string;
  siteId?: string;
  installationId?: string;
  hostname?: string;
  serial?: string;
  responsible?: string;
  tags: string[];
  lifecycle: Lifecycle;
  maintenanceUntil?: string;
  labelReference?: string;
  announcedAt?: string;
  activeIncidents?: number;
}

/** Filtres de la liste des postes. */
export interface AssetQuery {
  q?: string;
  groupId?: string;
  siteId?: string;
  tag?: string;
  lifecycle?: Lifecycle;
  includeRetired: boolean;
  cursor?: string;
  limit: number;
}

interface AssetRow {
  id: string;
  numero: string;
  nom: string;
  serie: string | null;
  revision: string;
  cycle: Lifecycle;
  maintenance_fin: Date | null;
  groupe_id: string | null;
  site_id: string | null;
  responsable: string | null;
  installation_id: string | null;
  installation_statut: string | null;
  derniere_vie: Date | null;
  seuil_secondes: string | null;
  annonce: string | null;
  annonce_le: Date | null;
  nom_hote: string | null;
  incidents_actifs: string;
  critiques: string;
  etiquettes: string[];
  reference: string | null;
}

/** Normalisation commune côté SQL : minuscules sans accents (la recherche ignore les accents, O5). */
function folded(expression: string): string {
  return `translate(lower(${expression}), '${ACCENTS_FROM}', '${ACCENTS_TO}')`;
}

const ASSET_SELECT = `
  SELECT b.id, b.numero, b.nom, b.serie, b.revision, b.cycle, b.maintenance_fin,
         a.groupe_id, g.site_id, a.responsable,
         inst.id AS installation_id, inst.statut AS installation_statut,
         p.derniere_vie, p.seuil_secondes, p.annonce, p.annonce_le,
         inv.nom_hote,
         (SELECT count(*) FROM incident inc
           WHERE inc.org_id = b.org_id AND inc.bien_id = b.id AND inc.etat IN ('open', 'acknowledged')) AS incidents_actifs,
         (SELECT count(*) FROM incident inc
           WHERE inc.org_id = b.org_id AND inc.bien_id = b.id AND inc.etat IN ('open', 'acknowledged')
             AND inc.gravite = 'critical') AS critiques,
         ARRAY(SELECT t.libelle FROM tag_bien t WHERE t.org_id = b.org_id AND t.bien_id = b.id ORDER BY t.libelle) AS etiquettes,
         (SELECT e.reference FROM etiquette e
           WHERE e.org_id = b.org_id AND e.bien_id = b.id AND e.revoquee_le IS NULL) AS reference
    FROM bien b
    LEFT JOIN affectation a ON a.org_id = b.org_id AND a.bien_id = b.id AND a.fin IS NULL
    LEFT JOIN groupe g ON g.org_id = a.org_id AND g.id = a.groupe_id
    LEFT JOIN LATERAL (
      SELECT i.id, i.statut FROM installation i
       WHERE i.org_id = b.org_id AND i.bien_id = b.id
       ORDER BY (i.statut = 'active') DESC, i.installe_le DESC LIMIT 1
    ) inst ON true
    LEFT JOIN presence p ON p.org_id = b.org_id AND p.installation_id = inst.id
    LEFT JOIN LATERAL (
      SELECT v.nom_hote FROM inventaire v
       WHERE v.org_id = b.org_id AND v.installation_id = inst.id
       ORDER BY v.releve_le DESC, v.id LIMIT 1
    ) inv ON true
   WHERE b.org_id = $1`;

/**
 * Postes d'une organisation (ADR 0016) : recherche, fiche, enregistrement manuel (O9), renommage historisé et
 * étiquettes techniques (O2, O5), cycle de vie (O6), affectations historisées (O4) et historique du poste.
 */
@Injectable()
export class AssetsService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  /** Valide les paramètres de liste. */
  static parse(query: Record<string, unknown>): AssetQuery {
    const text = (name: string, max: number): string | undefined => {
      const value = query[name];
      if (value === undefined || value === '') {
        return undefined;
      }
      if (typeof value !== 'string' || value.length > max) {
        throw Problems.invalidRequest(`${name} invalide.`);
      }
      return value;
    };
    const uuid = (name: string): string | undefined => {
      const value = text(name, 36);
      if (value !== undefined && !isUuid(value)) {
        throw Problems.invalidRequest(`${name} doit être un UUID.`);
      }
      return value?.toLowerCase();
    };
    const lifecycle = text('lifecycle', 20);
    if (lifecycle !== undefined && !LIFECYCLES.includes(lifecycle as Lifecycle)) {
      throw Problems.invalidRequest(
        'lifecycle doit valoir inService, inStock, maintenance ou retired.',
      );
    }
    const includeRetired = text('includeRetired', 5);
    if (includeRetired !== undefined && includeRetired !== 'true' && includeRetired !== 'false') {
      throw Problems.invalidRequest('includeRetired doit valoir true ou false.');
    }
    const limit = query.limit === undefined ? 200 : Number(query.limit);
    if (!Number.isInteger(limit) || limit < 1 || limit > 200) {
      throw Problems.invalidRequest('limit doit être compris entre 1 et 200.');
    }
    const tag = text('tag', 40);
    return {
      q: text('q', 100)?.trim() || undefined,
      groupId: uuid('groupId'),
      siteId: uuid('siteId'),
      tag: tag === undefined ? undefined : normalizeTag(tag),
      lifecycle: lifecycle as Lifecycle | undefined,
      includeRetired: includeRetired === 'true' || lifecycle === 'retired',
      cursor: text('cursor', 512),
      limit,
    };
  }

  /** Liste triée par numéro de parc, pages de 200 au plus (AssetPage). */
  async list(scope: OrganizationScope, query: AssetQuery) {
    const after = decodeCursor(query.cursor);
    const values: unknown[] = [
      scope.id,
      query.groupId ?? null,
      query.siteId ?? null,
      query.tag ?? null,
      query.lifecycle ?? null,
      query.includeRetired,
      after ?? null,
      query.limit + 1,
    ];
    let search = '';
    if (query.q !== undefined) {
      values.push(`%${fold(query.q)}%`, `%${query.q.toLowerCase().replace(/[^0-9a-f]/g, '')}%`);
      search = ` AND (
          ${folded('b.numero')} LIKE $9 OR ${folded('b.nom')} LIKE $9 OR ${folded("coalesce(b.serie, '')")} LIKE $9
          OR ${folded("coalesce(inv.nom_hote, '')")} LIKE $9 OR ${folded("coalesce(a.responsable, '')")} LIKE $9
          OR EXISTS (SELECT 1 FROM tag_bien t WHERE t.org_id = b.org_id AND t.bien_id = b.id AND ${folded('t.libelle')} LIKE $9)
          OR EXISTS (SELECT 1 FROM etiquette e WHERE e.org_id = b.org_id AND e.bien_id = b.id AND lower(e.reference) LIKE $9)
          OR (length($10) >= 8 AND EXISTS (
                SELECT 1 FROM interface_reseau r
                  JOIN inventaire v ON v.org_id = r.org_id AND v.id = r.inventaire_id
                 WHERE v.org_id = b.org_id AND v.installation_id = inst.id
                   AND regexp_replace(lower(coalesce(r.mac, '')), '[^0-9a-f]', '', 'g') LIKE $10)))`;
    }
    const rows = await this.runtime.database.query<AssetRow>(
      `${ASSET_SELECT}
         AND ($2::uuid IS NULL OR a.groupe_id = $2)
         AND ($3::uuid IS NULL OR g.site_id = $3)
         AND ($4::text IS NULL OR EXISTS (SELECT 1 FROM tag_bien t WHERE t.org_id = b.org_id AND t.bien_id = b.id AND t.libelle = $4))
         AND ($5::text IS NULL OR b.cycle = $5)
         AND ($6::boolean OR b.cycle <> 'retired')
         AND ($7::text IS NULL OR b.numero > $7)${search}
       ORDER BY b.numero
       LIMIT $8`,
      values,
    );
    const page = rows.rows.slice(0, query.limit);
    const items = page.map((row) => this.toBody(scope.id, row));
    const last = page[page.length - 1];
    return rows.rows.length > query.limit && last !== undefined
      ? { items, nextCursor: encodeCursor(last.numero) }
      : { items };
  }

  async read(scope: OrganizationScope, id: string, client: Queryable = this.runtime.database) {
    const row = (await client.query<AssetRow>(`${ASSET_SELECT} AND b.id = $2`, [scope.id, id]))
      .rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'ASSET_UNKNOWN', 'Poste inconnu');
    }
    return this.toBody(scope.id, row);
  }

  /** Enregistrement manuel d'un équipement sans agent (AssetInput, O9). */
  async create(
    scope: OrganizationScope,
    input: {
      name: string;
      groupId: string;
      serial?: string;
      responsible?: string;
      tags?: string[];
      lifecycle?: 'inService' | 'inStock';
    },
    traceId: string,
  ): Promise<AssetBody> {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    const name = cleanText(input.name, 120, 'Le nom');
    const tags = normalizeTags(input.tags ?? []);
    const id = randomUUID();
    await database.transaction(async (client) => {
      const site = await activeGroupSite(client, scope.id, input.groupId);
      const number = await nextAssetNumber(client, scope.id, site.id, site.prefixe);
      await client.query(
        `INSERT INTO bien (org_id, id, numero, nom, serie, statut, cycle, nom_personnalise)
         VALUES ($1, $2, $3, $4, $5, 'active', $6, true)`,
        [scope.id, id, number, name, input.serial?.trim() || null, input.lifecycle ?? 'inService'],
      );
      await client.query(
        `INSERT INTO affectation (org_id, id, bien_id, groupe_id, debut, responsable, auteur, motif)
         VALUES ($1, $2, $3, $4, $5, $6, 'localAdministrator', 'Enregistrement manuel')`,
        [scope.id, randomUUID(), id, input.groupId, now, cleanResponsible(input.responsible)],
      );
      await replaceTags(client, scope.id, id, tags);
      await event(client, scope.id, id, now, 'registered', { to: number }, null);
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'poste enregistre manuellement',
        result: `${number} ${name}`,
        correlation: traceId,
      });
    });
    return this.read(scope, id);
  }

  /** Renommage (nom d'usage, O2), numéro de série d'un poste sans agent et étiquettes techniques (AssetUpdate). */
  async update(
    scope: OrganizationScope,
    id: string,
    expected: number,
    input: { name: string; serial?: string; tags: string[] },
    traceId: string,
  ): Promise<AssetBody> {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    const name = cleanText(input.name, 120, 'Le nom');
    const tags = normalizeTags(input.tags);
    await database.transaction(async (client) => {
      const current = await lockAsset(client, scope.id, id);
      checkRevision(current.revision, expected, 'Poste');
      if (current.cycle === 'retired') {
        throw Problems.conflict('ASSET_RETIRED', 'Un poste réformé ne se modifie plus.');
      }
      const serial = input.serial?.trim() || null;
      if (input.serial !== undefined && serial !== current.serie) {
        const agents = await client.query(
          'SELECT 1 FROM installation WHERE org_id = $1 AND bien_id = $2 LIMIT 1',
          [scope.id, id],
        );
        if ((agents.rowCount ?? 0) > 0) {
          throw Problems.conflict(
            'SERIAL_FROM_AGENT',
            "Le numéro de série de ce poste est relevé par l'agent : il ne se saisit pas à la main.",
          );
        }
      }
      const renamed = name !== current.nom;
      await client.query(
        `UPDATE bien SET nom = $3, nom_personnalise = nom_personnalise OR $4, serie = $5, revision = revision + 1
          WHERE org_id = $1 AND id = $2`,
        [scope.id, id, name, renamed, input.serial === undefined ? current.serie : serial],
      );
      await replaceTags(client, scope.id, id, tags);
      if (renamed) {
        await event(client, scope.id, id, now, 'renamed', { from: current.nom, to: name }, null);
        await audit(client, {
          at: now,
          category: 'administration',
          action: 'poste renomme',
          result: `${current.numero} : ${current.nom} -> ${name}`,
          correlation: traceId,
        });
      }
    });
    return this.read(scope, id);
  }

  /** Changement de cycle de vie (LifecycleChange, O6) ; la réforme révoque l'agent et clôt affectation et incidents. */
  async changeLifecycle(
    scope: OrganizationScope,
    id: string,
    expected: number,
    input: { lifecycle: Lifecycle; reason: string; maintenanceUntil?: string },
    traceId: string,
  ): Promise<AssetBody> {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    const reason = cleanText(input.reason, 240, 'Le motif');
    let until: Date | null = null;
    if (input.maintenanceUntil !== undefined) {
      if (input.lifecycle !== 'maintenance') {
        throw Problems.invalidRequest('maintenanceUntil n’est admis qu’avec la maintenance.');
      }
      until = new Date(input.maintenanceUntil);
      if (until.getTime() <= now.getTime()) {
        throw Problems.invalidRequest('La fin de maintenance doit être dans le futur.');
      }
    }
    await database.transaction(async (client) => {
      const current = await lockAsset(client, scope.id, id);
      checkRevision(current.revision, expected, 'Poste');
      if (current.cycle === 'retired') {
        throw Problems.conflict('ASSET_RETIRED', 'La réforme est définitive.');
      }
      const retired = input.lifecycle === 'retired';
      await client.query(
        `UPDATE bien SET cycle = $3, maintenance_fin = $4, statut = $5, retire_le = $6, revision = revision + 1
          WHERE org_id = $1 AND id = $2`,
        [
          scope.id,
          id,
          input.lifecycle,
          until,
          retired ? 'retired' : 'active',
          retired ? now : null,
        ],
      );
      if (retired) {
        const installations = await client.query<{ id: string }>(
          "SELECT id FROM installation WHERE org_id = $1 AND bien_id = $2 AND statut = 'active'",
          [scope.id, id],
        );
        for (const installation of installations.rows) {
          await revokeInstallation(
            client,
            scope.id,
            installation.id,
            now,
            `reforme : ${reason}`,
            traceId,
          );
        }
        await client.query(
          'UPDATE affectation SET fin = $3 WHERE org_id = $1 AND bien_id = $2 AND fin IS NULL',
          [scope.id, id, now],
        );
        const incidents = await client.query<{ id: string; revision: string }>(
          "SELECT id, revision FROM incident WHERE org_id = $1 AND bien_id = $2 AND etat <> 'closed'",
          [scope.id, id],
        );
        for (const incident of incidents.rows) {
          await changeIncidentState(client, scope.id, {
            id: incident.id,
            expectedRevision: Number(incident.revision),
            state: 'closed',
            at: now,
            actor: 'localAdministrator',
            comment: 'Poste réformé.',
          });
        }
      }
      const detail: Record<string, string> = { lifecycle: input.lifecycle };
      if (until !== null) {
        detail.maintenanceUntil = toContractDate(until);
      }
      await event(client, scope.id, id, now, 'lifecycle', detail, reason);
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'cycle de vie modifie',
        result: `${current.numero} : ${current.cycle} -> ${input.lifecycle} (${reason})`,
        correlation: traceId,
      });
    });
    return this.read(scope, id);
  }

  /**
   * Affectation (AssignmentInput, O4) : clôt l'affectation en cours et en ouvre une nouvelle vers le groupe et le
   * responsable donnés, dans la même transaction ; sans changement, rien n'est écrit.
   */
  async assign(
    scope: OrganizationScope,
    id: string,
    expected: number,
    input: { groupId: string; reason: string; responsible?: string },
    traceId: string,
  ): Promise<AssetBody> {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    const reason = cleanText(input.reason, 240, 'Le motif');
    const responsible = cleanResponsible(input.responsible);
    await database.transaction(async (client) => {
      const current = await lockAsset(client, scope.id, id);
      checkRevision(current.revision, expected, 'Poste');
      if (current.cycle === 'retired') {
        throw Problems.conflict('ASSET_RETIRED', 'Un poste réformé ne s’affecte plus.');
      }
      await activeGroupSite(client, scope.id, input.groupId);
      const open = (
        await client.query<{ id: string; groupe_id: string; responsable: string | null }>(
          'SELECT id, groupe_id, responsable FROM affectation WHERE org_id = $1 AND bien_id = $2 AND fin IS NULL FOR UPDATE',
          [scope.id, id],
        )
      ).rows[0];
      if (
        open !== undefined &&
        open.groupe_id === input.groupId &&
        open.responsable === responsible
      ) {
        return;
      }
      if (open !== undefined) {
        await client.query('UPDATE affectation SET fin = $3 WHERE org_id = $1 AND id = $2', [
          scope.id,
          open.id,
          now,
        ]);
      }
      await client.query(
        `INSERT INTO affectation (org_id, id, bien_id, groupe_id, debut, responsable, auteur, motif)
         VALUES ($1, $2, $3, $4, $5, $6, 'localAdministrator', $7)`,
        [scope.id, randomUUID(), id, input.groupId, now, responsible, reason],
      );
      await client.query('UPDATE bien SET revision = revision + 1 WHERE org_id = $1 AND id = $2', [
        scope.id,
        id,
      ]);
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'poste affecte',
        result: `${current.numero} -> groupe ${input.groupId}${responsible === null ? '' : `, ${responsible}`} (${reason})`,
        correlation: traceId,
      });
    });
    return this.read(scope, id);
  }

  /** Historique des affectations, de la plus récente à la plus ancienne (AssignmentPage). */
  async assignments(scope: OrganizationScope, id: string) {
    await this.read(scope, id);
    const rows = await this.runtime.database.query<{
      id: string;
      groupe_id: string;
      groupe: string;
      site_id: string;
      site: string;
      debut: Date;
      fin: Date | null;
      responsable: string | null;
      auteur: string;
      motif: string;
    }>(
      `SELECT a.id, a.groupe_id, g.nom AS groupe, s.id AS site_id, s.nom AS site, a.debut, a.fin,
              a.responsable, a.auteur, a.motif
         FROM affectation a
         JOIN groupe g ON g.org_id = a.org_id AND g.id = a.groupe_id
         JOIN site s ON s.org_id = g.org_id AND s.id = g.site_id
        WHERE a.org_id = $1 AND a.bien_id = $2
        ORDER BY a.debut DESC, a.fin DESC NULLS FIRST
        LIMIT 200`,
      [scope.id, id],
    );
    return {
      items: rows.rows.map((row) => {
        const item: Record<string, unknown> = {
          id: row.id,
          groupId: row.groupe_id,
          groupName: row.groupe,
          siteId: row.site_id,
          siteName: row.site,
          startedAt: toContractDate(row.debut),
          actor: row.auteur,
          reason: row.motif,
        };
        if (row.fin !== null) {
          item.endedAt = toContractDate(row.fin);
        }
        if (row.responsable !== null) {
          item.responsible = row.responsable;
        }
        return item;
      }),
    };
  }

  /** Historique du poste hors affectations (AssetEventPage). */
  async events(scope: OrganizationScope, id: string) {
    await this.read(scope, id);
    const rows = await this.runtime.database.query<{
      id: string;
      date_action: Date;
      nature: string;
      detail: Record<string, string>;
      motif: string | null;
      auteur: string;
    }>(
      `SELECT id, date_action, nature, detail, motif, auteur FROM evenement_bien
        WHERE org_id = $1 AND bien_id = $2 ORDER BY date_action DESC, id DESC LIMIT 200`,
      [scope.id, id],
    );
    return {
      items: rows.rows.map((row) => {
        const item: Record<string, unknown> = {
          id: row.id,
          at: toContractDate(row.date_action),
          kind: row.nature,
          actor: row.auteur,
          detail: row.detail,
        };
        if (row.motif !== null) {
          item.reason = row.motif;
        }
        return item;
      }),
    };
  }

  /** Étiquettes techniques utilisées dans l'organisation (TagList), pour la saisie assistée. */
  async tags(scope: OrganizationScope) {
    const rows = await this.runtime.database.query<{ libelle: string }>(
      'SELECT DISTINCT libelle FROM tag_bien WHERE org_id = $1 ORDER BY libelle LIMIT 1000',
      [scope.id],
    );
    return { items: rows.rows.map((row) => row.libelle) };
  }

  private toBody(organizationId: string, row: AssetRow): AssetBody {
    const now = this.runtime.clock.now();
    let agent: string;
    if (row.installation_id === null) {
      agent = 'notEnrolled';
    } else if (row.installation_statut !== 'active') {
      agent = 'revoked';
    } else {
      agent = presenceOf(row, now);
    }
    const body: AssetBody = {
      id: row.id,
      assetNumber: row.numero,
      name: row.nom,
      revision: Number(row.revision),
      agent,
      health:
        Number(row.critiques) > 0
          ? 'critical'
          : Number(row.incidents_actifs) > 0
            ? 'warning'
            : 'normal',
      maintenance: row.cycle === 'maintenance',
      organizationId,
      tags: row.etiquettes,
      lifecycle: row.cycle,
      activeIncidents: Number(row.incidents_actifs),
    };
    const optional: Partial<AssetBody> = {
      groupId: row.groupe_id ?? undefined,
      siteId: row.site_id ?? undefined,
      installationId: row.installation_id ?? undefined,
      hostname: row.nom_hote ?? undefined,
      serial: row.serie ?? undefined,
      responsible: row.responsable ?? undefined,
      labelReference: row.reference ?? undefined,
      lastSeenAt: row.derniere_vie === null ? undefined : toContractDate(row.derniere_vie),
      maintenanceUntil:
        row.maintenance_fin === null ? undefined : toContractDate(row.maintenance_fin),
      announcedAt:
        row.annonce_le !== null && (agent === 'suspended' || agent === 'shutdown')
          ? toContractDate(row.annonce_le)
          : undefined,
    };
    for (const [key, value] of Object.entries(optional)) {
      if (value !== undefined) {
        (body as unknown as Record<string, unknown>)[key] = value;
      }
    }
    return body;
  }
}

/** Libellé d'étiquette normalisé : minuscules, espaces remplacés par des tirets (O5). */
export function normalizeTag(tag: string): string {
  const value = tag.trim().toLocaleLowerCase('fr-FR').replace(/\s+/g, '-');
  if (value.length < 2 || value.length > 40) {
    throw Problems.invalidRequest(`Étiquette « ${tag} » : 2 à 40 caractères.`);
  }
  return value;
}

/** Ensemble d'étiquettes normalisées, sans doublon, 20 au plus. */
export function normalizeTags(tags: readonly string[]): string[] {
  const unique = [...new Set(tags.map(normalizeTag))].sort();
  if (unique.length > 20) {
    throw Problems.invalidRequest('20 étiquettes techniques au plus par poste.');
  }
  return unique;
}

/** Texte replié pour la recherche : minuscules sans accents. */
export function fold(text: string): string {
  return text
    .toLowerCase()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/œ/g, 'o')
    .replace(/æ/g, 'a');
}

function cleanText(value: string, max: number, what: string): string {
  const text = value.trim().replace(/\s+/g, ' ');
  if (text.length === 0 || text.length > max) {
    throw Problems.invalidRequest(`${what} doit contenir de 1 à ${max} caractères.`);
  }
  return text;
}

function cleanResponsible(value: string | undefined): string | null {
  if (value === undefined) {
    return null;
  }
  const text = value.trim().replace(/\s+/g, ' ');
  if (text.length === 0) {
    return null;
  }
  if (text.length > 120) {
    throw Problems.invalidRequest('Le responsable doit contenir 120 caractères au plus.');
  }
  return text;
}

async function lockAsset(
  client: Queryable,
  organizationId: string,
  id: string,
): Promise<{
  numero: string;
  nom: string;
  serie: string | null;
  cycle: Lifecycle;
  revision: string;
}> {
  const row = (
    await client.query<{
      numero: string;
      nom: string;
      serie: string | null;
      cycle: Lifecycle;
      revision: string;
    }>(
      'SELECT numero, nom, serie, cycle, revision FROM bien WHERE org_id = $1 AND id = $2 FOR UPDATE',
      [organizationId, id],
    )
  ).rows[0];
  if (row === undefined) {
    throw new ProblemException(404, 'ASSET_UNKNOWN', 'Poste inconnu');
  }
  return row;
}

async function activeGroupSite(
  client: Queryable,
  organizationId: string,
  groupId: string,
): Promise<{ id: string; prefixe: string }> {
  const row = (
    await client.query<{ id: string; prefixe: string }>(
      `SELECT s.id, s.prefixe FROM groupe g JOIN site s ON s.org_id = g.org_id AND s.id = g.site_id
        WHERE g.org_id = $1 AND g.id = $2 AND g.archive_le IS NULL AND s.archive_le IS NULL`,
      [organizationId, groupId],
    )
  ).rows[0];
  if (row === undefined) {
    throw new ProblemException(404, 'GROUP_UNKNOWN', 'Groupe inconnu ou archivé');
  }
  return row;
}

async function replaceTags(
  client: Queryable,
  organizationId: string,
  assetId: string,
  tags: readonly string[],
): Promise<void> {
  await client.query(
    'DELETE FROM tag_bien WHERE org_id = $1 AND bien_id = $2 AND NOT (libelle = ANY($3::text[]))',
    [organizationId, assetId, tags],
  );
  await client.query(
    `INSERT INTO tag_bien (org_id, bien_id, libelle)
     SELECT $1, $2, unnest($3::text[]) ON CONFLICT DO NOTHING`,
    [organizationId, assetId, tags],
  );
}

/** Ajoute une ligne à l'historique du poste (evenement_bien). */
export async function event(
  client: Queryable,
  organizationId: string,
  assetId: string,
  at: Date,
  kind: 'registered' | 'renamed' | 'lifecycle' | 'labelIssued' | 'labelReplaced' | 'reenrolled',
  detail: Record<string, string>,
  reason: string | null,
  actor: 'server' | 'localAdministrator' = 'localAdministrator',
): Promise<void> {
  await client.query(
    `INSERT INTO evenement_bien (org_id, id, bien_id, date_action, nature, detail, motif, auteur)
     VALUES ($1, $2, $3, $4, $5, $6, $7, $8)`,
    [organizationId, randomUUID(), assetId, at, kind, JSON.stringify(detail), reason, actor],
  );
}

function encodeCursor(number: string): string {
  return Buffer.from(number, 'utf8').toString('base64url');
}

function decodeCursor(cursor: string | undefined): string | undefined {
  if (cursor === undefined) {
    return undefined;
  }
  const value = Buffer.from(cursor, 'base64url').toString('utf8');
  if (value.length === 0 || value.length > 60) {
    throw Problems.invalidRequest('cursor invalide.');
  }
  return value;
}
