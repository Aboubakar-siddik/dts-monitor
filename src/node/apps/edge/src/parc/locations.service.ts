import { randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { audit } from '../audit/audit';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import { SqlState, hasSqlState, type Queryable } from '../database/database';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import {
  type OrganizationScope,
  checkRevision,
  expirePendingInvitations,
  requireActive,
} from './scope';

/** Site ou groupe au format du contrat (Location). */
export interface LocationBody {
  id: string;
  name: string;
  kind: 'site' | 'group';
  parentId?: string;
  revision: number;
  organizationId: string;
  prefix?: string;
  timeZone?: string;
  latitude?: number;
  longitude?: number;
  archivedAt?: string;
  assetCount: number;
  numbersIssued?: boolean;
}

/** Entrée SiteInput du contrat. */
export interface SiteInput {
  name: string;
  prefix: string;
  timeZone: string;
  latitude?: number;
  longitude?: number;
}

/** Entrée GroupInput du contrat. */
export interface GroupInput {
  name: string;
  siteId: string;
}

interface SiteRow {
  id: string;
  nom: string;
  prefixe: string;
  fuseau: string;
  latitude: number | null;
  longitude: number | null;
  archive_le: Date | null;
  revision: string;
  postes: string;
  numeros: boolean;
}

interface GroupRow {
  id: string;
  site_id: string;
  nom: string;
  archive_le: Date | null;
  revision: string;
  postes: string;
}

const SITE_SELECT = `
  SELECT s.id, s.nom, s.prefixe, s.fuseau, s.latitude, s.longitude, s.archive_le, s.revision,
         (SELECT count(*) FROM affectation a JOIN groupe g ON g.org_id = a.org_id AND g.id = a.groupe_id
           WHERE a.org_id = s.org_id AND g.site_id = s.id AND a.fin IS NULL) AS postes,
         EXISTS (SELECT 1 FROM bien b WHERE b.org_id = s.org_id AND b.numero LIKE s.prefixe || '-PC-%') AS numeros
    FROM site s
   WHERE s.org_id = $1`;

const GROUP_SELECT = `
  SELECT g.id, g.site_id, g.nom, g.archive_le, g.revision,
         (SELECT count(*) FROM affectation a
           WHERE a.org_id = g.org_id AND a.groupe_id = g.id AND a.fin IS NULL) AS postes
    FROM groupe g
   WHERE g.org_id = $1`;

/**
 * Sites et groupes d'une organisation (ADR 0016, O2 et O3) : création, modification avec contrôle de version,
 * archivage (site vide de groupes actifs, groupe sans poste affecté), restauration, suppression réservée aux
 * éléments jamais utilisés. Le préfixe d'un site reste modifiable tant qu'aucun numéro n'a été émis avec lui.
 */
@Injectable()
export class LocationsService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async list(
    scope: OrganizationScope,
    includeArchived: boolean,
  ): Promise<{ items: LocationBody[] }> {
    const { database } = this.runtime;
    const filter = includeArchived ? '' : ' AND s.archive_le IS NULL';
    const groupFilter = includeArchived ? '' : ' AND g.archive_le IS NULL';
    const [sites, groups] = await Promise.all([
      database.query<SiteRow>(`${SITE_SELECT}${filter} ORDER BY s.nom, s.id`, [scope.id]),
      database.query<GroupRow>(`${GROUP_SELECT}${groupFilter} ORDER BY g.nom, g.id`, [scope.id]),
    ]);
    const siteIds = new Set(sites.rows.map((row) => row.id));
    return {
      items: [
        ...sites.rows.map((row) => siteBody(scope.id, row)),
        ...groups.rows
          .filter((row) => siteIds.has(row.site_id))
          .map((row) => groupBody(scope.id, row)),
      ],
    };
  }

  async createSite(scope: OrganizationScope, input: SiteInput, traceId: string) {
    requireActive(scope);
    const { database, clock, context } = this.runtime;
    const now = clock.now();
    const site = validateSite(input);
    const id = randomUUID();
    await this.write(async (client) => {
      await client.query(
        `INSERT INTO site (org_id, id, serveur_id, prefixe, nom, fuseau, latitude, longitude)
         VALUES ($1, $2, $3, $4, $5, $6, $7, $8)`,
        [
          scope.id,
          id,
          context.serverId,
          site.prefix,
          site.name,
          site.timeZone,
          site.latitude ?? null,
          site.longitude ?? null,
        ],
      );
      await this.log(client, now, 'site cree', `${site.prefix} ${site.name}`, traceId);
    });
    return this.readSite(database, scope.id, id);
  }

  async updateSite(
    scope: OrganizationScope,
    id: string,
    expected: number,
    input: SiteInput,
    traceId: string,
  ) {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    const site = validateSite(input);
    await this.write(async (client) => {
      const current = await this.lockSite(client, scope.id, id);
      checkRevision(current.revision, expected, 'Site');
      if (current.prefixe !== site.prefix && current.numeros) {
        throw Problems.conflict(
          'PREFIX_LOCKED',
          'Des numéros de parc ont déjà été attribués avec ce préfixe : il ne peut plus changer.',
        );
      }
      await client.query(
        `UPDATE site SET prefixe = $3, nom = $4, fuseau = $5, latitude = $6, longitude = $7,
                revision = revision + 1
          WHERE org_id = $1 AND id = $2`,
        [
          scope.id,
          id,
          site.prefix,
          site.name,
          site.timeZone,
          site.latitude ?? null,
          site.longitude ?? null,
        ],
      );
      await this.log(client, now, 'site modifie', `${id} : ${site.prefix} ${site.name}`, traceId);
    });
    return this.readSite(database, scope.id, id);
  }

  async archiveSite(scope: OrganizationScope, id: string, expected: number, traceId: string) {
    const { database, clock } = this.runtime;
    const now = clock.now();
    await database.transaction(async (client) => {
      const current = await this.lockSite(client, scope.id, id);
      checkRevision(current.revision, expected, 'Site');
      if (current.archive_le !== null) {
        return;
      }
      const groups = await client.query(
        'SELECT 1 FROM groupe WHERE org_id = $1 AND site_id = $2 AND archive_le IS NULL LIMIT 1',
        [scope.id, id],
      );
      if ((groups.rowCount ?? 0) > 0) {
        throw Problems.conflict('SITE_NOT_EMPTY', "Archivez d'abord tous les groupes du site.");
      }
      await client.query(
        'UPDATE site SET archive_le = $3, revision = revision + 1 WHERE org_id = $1 AND id = $2',
        [scope.id, id, now],
      );
      await this.log(client, now, 'site archive', `${current.prefixe} ${current.nom}`, traceId);
    });
    return this.readSite(database, scope.id, id);
  }

  async restoreSite(scope: OrganizationScope, id: string, expected: number, traceId: string) {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    await database.transaction(async (client) => {
      const current = await this.lockSite(client, scope.id, id);
      checkRevision(current.revision, expected, 'Site');
      if (current.archive_le === null) {
        return;
      }
      await client.query(
        'UPDATE site SET archive_le = NULL, revision = revision + 1 WHERE org_id = $1 AND id = $2',
        [scope.id, id],
      );
      await this.log(client, now, 'site restaure', `${current.prefixe} ${current.nom}`, traceId);
    });
    return this.readSite(database, scope.id, id);
  }

  async deleteSite(scope: OrganizationScope, id: string, expected: number, traceId: string) {
    const { database, clock } = this.runtime;
    const now = clock.now();
    await database.transaction(async (client) => {
      const current = await this.lockSite(client, scope.id, id);
      checkRevision(current.revision, expected, 'Site');
      const groups = await client.query('SELECT 1 FROM groupe WHERE org_id = $1 AND site_id = $2', [
        scope.id,
        id,
      ]);
      if ((groups.rowCount ?? 0) > 0 || current.numeros) {
        throw Problems.conflict(
          'SITE_IN_USE',
          'Ce site a déjà servi (groupes ou numéros de parc) : archivez-le plutôt que de le supprimer.',
        );
      }
      await client.query('DELETE FROM site WHERE org_id = $1 AND id = $2', [scope.id, id]);
      await this.log(client, now, 'site supprime', `${current.prefixe} ${current.nom}`, traceId);
    });
  }

  async createGroup(scope: OrganizationScope, input: GroupInput, traceId: string) {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    const name = cleanName(input.name);
    const id = randomUUID();
    await this.write(async (client) => {
      await this.requireActiveSite(client, scope.id, input.siteId);
      await client.query('INSERT INTO groupe (org_id, id, site_id, nom) VALUES ($1, $2, $3, $4)', [
        scope.id,
        id,
        input.siteId,
        name,
      ]);
      await this.log(client, now, 'groupe cree', `${name} (site ${input.siteId})`, traceId);
    });
    return this.readGroup(database, scope.id, id);
  }

  /** Renommage et déplacement vers un autre site de l'organisation ; les affectations des postes ne changent pas. */
  async updateGroup(
    scope: OrganizationScope,
    id: string,
    expected: number,
    input: GroupInput,
    traceId: string,
  ) {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    const name = cleanName(input.name);
    await this.write(async (client) => {
      const current = await this.lockGroup(client, scope.id, id);
      checkRevision(current.revision, expected, 'Groupe');
      if (current.site_id !== input.siteId) {
        await this.requireActiveSite(client, scope.id, input.siteId);
      }
      await client.query(
        'UPDATE groupe SET nom = $3, site_id = $4, revision = revision + 1 WHERE org_id = $1 AND id = $2',
        [scope.id, id, name, input.siteId],
      );
      await this.log(
        client,
        now,
        'groupe modifie',
        `${id} : ${name}${current.site_id === input.siteId ? '' : `, deplace vers le site ${input.siteId}`}`,
        traceId,
      );
    });
    return this.readGroup(database, scope.id, id);
  }

  async archiveGroup(scope: OrganizationScope, id: string, expected: number, traceId: string) {
    const { database, clock } = this.runtime;
    const now = clock.now();
    await database.transaction(async (client) => {
      const current = await this.lockGroup(client, scope.id, id);
      checkRevision(current.revision, expected, 'Groupe');
      if (current.archive_le !== null) {
        return;
      }
      if (Number(current.postes) > 0) {
        throw Problems.conflict(
          'GROUP_NOT_EMPTY',
          `Déplacez ou réformez d'abord les ${current.postes} poste(s) de ce groupe.`,
        );
      }
      await client.query(
        'UPDATE groupe SET archive_le = $3, revision = revision + 1 WHERE org_id = $1 AND id = $2',
        [scope.id, id, now],
      );
      await expirePendingInvitations(client, scope.id, [id], now);
      await this.log(client, now, 'groupe archive', `${current.nom}`, traceId);
    });
    return this.readGroup(database, scope.id, id);
  }

  async restoreGroup(scope: OrganizationScope, id: string, expected: number, traceId: string) {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    await database.transaction(async (client) => {
      const current = await this.lockGroup(client, scope.id, id);
      checkRevision(current.revision, expected, 'Groupe');
      if (current.archive_le === null) {
        return;
      }
      await this.requireActiveSite(client, scope.id, current.site_id);
      await client.query(
        'UPDATE groupe SET archive_le = NULL, revision = revision + 1 WHERE org_id = $1 AND id = $2',
        [scope.id, id],
      );
      await this.log(client, now, 'groupe restaure', `${current.nom}`, traceId);
    });
    return this.readGroup(database, scope.id, id);
  }

  async deleteGroup(scope: OrganizationScope, id: string, expected: number, traceId: string) {
    const { database, clock, context } = this.runtime;
    const now = clock.now();
    if (id === context.defaultGroupId) {
      throw Problems.conflict(
        'GROUP_DEFAULT',
        'Le groupe par défaut du serveur ne peut pas être supprimé ; archivez-le si besoin.',
      );
    }
    await database.transaction(async (client) => {
      const current = await this.lockGroup(client, scope.id, id);
      checkRevision(current.revision, expected, 'Groupe');
      const used = await client.query(
        `SELECT 1 WHERE EXISTS (SELECT 1 FROM affectation WHERE org_id = $1 AND groupe_id = $2)
                     OR EXISTS (SELECT 1 FROM invitation WHERE org_id = $1 AND groupe_id = $2
                                AND consommee_le IS NOT NULL)`,
        [scope.id, id],
      );
      if ((used.rowCount ?? 0) > 0) {
        throw Problems.conflict(
          'GROUP_IN_USE',
          'Ce groupe a déjà accueilli des postes : archivez-le plutôt que de le supprimer.',
        );
      }
      await client.query('DELETE FROM invitation WHERE org_id = $1 AND groupe_id = $2', [
        scope.id,
        id,
      ]);
      await client.query('DELETE FROM groupe WHERE org_id = $1 AND id = $2', [scope.id, id]);
      await this.log(client, now, 'groupe supprime', `${current.nom}`, traceId);
    });
  }

  private async readSite(client: Queryable, organizationId: string, id: string) {
    const row = (await client.query<SiteRow>(`${SITE_SELECT} AND s.id = $2`, [organizationId, id]))
      .rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'SITE_UNKNOWN', 'Site inconnu');
    }
    return siteBody(organizationId, row);
  }

  private async readGroup(client: Queryable, organizationId: string, id: string) {
    const row = (
      await client.query<GroupRow>(`${GROUP_SELECT} AND g.id = $2`, [organizationId, id])
    ).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'GROUP_UNKNOWN', 'Groupe inconnu');
    }
    return groupBody(organizationId, row);
  }

  private async lockSite(client: Queryable, organizationId: string, id: string): Promise<SiteRow> {
    await client.query('SELECT 1 FROM site WHERE org_id = $1 AND id = $2 FOR UPDATE', [
      organizationId,
      id,
    ]);
    const row = (await client.query<SiteRow>(`${SITE_SELECT} AND s.id = $2`, [organizationId, id]))
      .rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'SITE_UNKNOWN', 'Site inconnu');
    }
    return row;
  }

  private async lockGroup(
    client: Queryable,
    organizationId: string,
    id: string,
  ): Promise<GroupRow> {
    await client.query('SELECT 1 FROM groupe WHERE org_id = $1 AND id = $2 FOR UPDATE', [
      organizationId,
      id,
    ]);
    const row = (
      await client.query<GroupRow>(`${GROUP_SELECT} AND g.id = $2`, [organizationId, id])
    ).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'GROUP_UNKNOWN', 'Groupe inconnu');
    }
    return row;
  }

  private async requireActiveSite(client: Queryable, organizationId: string, siteId: string) {
    const site = await client.query(
      'SELECT 1 FROM site WHERE org_id = $1 AND id = $2 AND archive_le IS NULL',
      [organizationId, siteId],
    );
    if ((site.rowCount ?? 0) === 0) {
      throw new ProblemException(404, 'SITE_UNKNOWN', 'Site inconnu ou archivé');
    }
  }

  /** Écriture avec traduction des doublons (préfixe ou nom de groupe déjà pris). */
  private async write(work: (client: Queryable) => Promise<void>): Promise<void> {
    try {
      await this.runtime.database.transaction(work);
    } catch (error) {
      if (hasSqlState(error, SqlState.uniqueViolation)) {
        const constraint = String((error as { constraint?: unknown }).constraint ?? '');
        throw constraint.includes('prefixe')
          ? Problems.conflict('PREFIX_TAKEN', 'Ce préfixe est déjà utilisé par un autre site.')
          : Problems.conflict('GROUP_NAME_TAKEN', 'Ce site a déjà un groupe de ce nom.');
      }
      throw error;
    }
  }

  private async log(
    client: Queryable,
    at: Date,
    action: string,
    result: string,
    traceId: string,
  ): Promise<void> {
    await audit(client, { at, category: 'administration', action, result, correlation: traceId });
  }
}

function cleanName(name: string): string {
  const label = name.trim().replace(/\s+/g, ' ');
  if (label.length === 0 || label.length > 120) {
    throw Problems.invalidRequest('Le nom doit contenir de 1 à 120 caractères.');
  }
  return label;
}

function validateSite(input: SiteInput): SiteInput {
  const prefix = input.prefix.trim().toUpperCase();
  if (!/^[A-Z0-9]{2,8}$/.test(prefix)) {
    throw Problems.invalidRequest(
      'Le préfixe doit contenir de 2 à 8 lettres majuscules ou chiffres.',
    );
  }
  const timeZone = input.timeZone.trim();
  try {
    new Intl.DateTimeFormat('fr-FR', { timeZone }).format(0);
  } catch {
    throw Problems.invalidRequest(`Fuseau horaire inconnu : ${timeZone}.`);
  }
  if ((input.latitude === undefined) !== (input.longitude === undefined)) {
    throw Problems.invalidRequest('Latitude et longitude se renseignent ensemble.');
  }
  return {
    name: cleanName(input.name),
    prefix,
    timeZone,
    latitude: input.latitude,
    longitude: input.longitude,
  };
}

function siteBody(organizationId: string, row: SiteRow): LocationBody {
  const body: LocationBody = {
    id: row.id,
    name: row.nom,
    kind: 'site',
    revision: Number(row.revision),
    organizationId,
    prefix: row.prefixe,
    timeZone: row.fuseau,
    assetCount: Number(row.postes),
    numbersIssued: row.numeros,
  };
  if (row.latitude !== null && row.longitude !== null) {
    body.latitude = row.latitude;
    body.longitude = row.longitude;
  }
  if (row.archive_le !== null) {
    body.archivedAt = toContractDate(row.archive_le);
  }
  return body;
}

function groupBody(organizationId: string, row: GroupRow): LocationBody {
  const body: LocationBody = {
    id: row.id,
    name: row.nom,
    kind: 'group',
    parentId: row.site_id,
    revision: Number(row.revision),
    organizationId,
    assetCount: Number(row.postes),
  };
  if (row.archive_le !== null) {
    body.archivedAt = toContractDate(row.archive_le);
  }
  return body;
}
