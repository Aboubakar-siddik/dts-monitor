import { randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { type AgentPresence, presenceOf } from '../alerts/presence';
import { audit } from '../audit/audit';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import type { Queryable } from '../database/database';
import { readSchemaVersion } from '../database/migrator';
import {
  INVITATION_LIFETIME_MS,
  generateInvitationCode,
  invitationDigest,
  normalizeInvitationCode,
} from '../enrollment/invitation-code';
import { lanAddresses } from '../pki/network-names';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import { EDGE_VERSION } from '../version';

/** État effectif d'une installation vu par le serveur. */
export type InstallationState = AgentPresence | 'revoked' | 'retired';

/** Ligne de la liste des postes. */
export interface InstallationSummary {
  installationId: string;
  assetId: string;
  assetNumber: string;
  assetName: string;
  serialNumber: string | null;
  /** Groupe de l'affectation en cours (vide pour un poste réformé). */
  groupName: string;
  status: string;
  state: InstallationState;
  agentVersion: string;
  enrolledAt: string;
  lastSeenAt: string | null;
  certificateExpiresAt: string | null;
  lastInventoryAt: string | null;
  lastBatchAt: string | null;
  /** Date de l'annonce de veille ou d'arrêt, si le poste en a envoyé une depuis son dernier signe de vie. */
  announcedAt: string | null;
  /** Santé : plus haute gravité des incidents ouverts ou pris en charge. */
  health: 'normal' | 'warning' | 'critical';
  activeIncidents: number;
}

interface InstallationRow {
  id: string;
  statut: string;
  version: string;
  installe_le: Date;
  bien_id: string;
  numero: string;
  nom: string;
  serie: string | null;
  groupe: string | null;
  derniere_vie: Date | null;
  seuil_secondes: string | null;
  annonce: string | null;
  annonce_le: Date | null;
  incidents_actifs: string;
  critiques: string;
  cert_exp: Date | null;
  last_inventory: Date | null;
  last_batch: Date | null;
}

const INSTALLATIONS_QUERY = `
  SELECT i.id, i.statut, i.version, i.installe_le,
         b.id AS bien_id, b.numero, b.nom, b.serie,
         g.nom AS groupe,
         p.derniere_vie, p.seuil_secondes, p.annonce, p.annonce_le,
         (SELECT count(*) FROM incident inc
           WHERE inc.org_id = i.org_id AND inc.bien_id = i.bien_id AND inc.etat IN ('open', 'acknowledged')) AS incidents_actifs,
         (SELECT count(*) FROM incident inc
           WHERE inc.org_id = i.org_id AND inc.bien_id = i.bien_id AND inc.etat IN ('open', 'acknowledged')
             AND inc.gravite = 'critical') AS critiques,
         (SELECT max(c.expiration) FROM certificat c
           WHERE c.org_id = i.org_id AND c.installation_id = i.id AND c.revoque_le IS NULL) AS cert_exp,
         (SELECT max(v.releve_le) FROM inventaire v
           WHERE v.org_id = i.org_id AND v.installation_id = i.id) AS last_inventory,
         (SELECT max(r.recu_le) FROM reception r
           WHERE r.org_id = i.org_id AND r.installation_id = i.id) AS last_batch
    FROM installation i
    JOIN bien b ON b.org_id = i.org_id AND b.id = i.bien_id
    LEFT JOIN affectation a ON a.org_id = b.org_id AND a.bien_id = b.id AND a.fin IS NULL
    LEFT JOIN groupe g ON g.org_id = a.org_id AND g.id = a.groupe_id
    LEFT JOIN presence p ON p.org_id = i.org_id AND p.installation_id = i.id
   WHERE i.org_id = $1`;

/**
 * API d'administration locale utilisée par le gestionnaire graphique du serveur : état, codes d'enrôlement,
 * postes enrôlés et leurs dernières données, révocation. Hors contrat public (pas de comptes techniciens ici).
 */
@Injectable()
export class AdminService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async status() {
    const { database, context, pki, config, ports, validator, startedAt } = this.runtime;
    const reachable = await database.ping();
    const schemaVersion = reachable
      ? await readSchemaVersion((text) => database.query(text))
      : null;
    const installations = reachable ? await this.listInstallations(context.organizationId) : [];
    const addresses = lanAddresses(pki.coveredNames);
    const groups = reachable
      ? (
          await database.query<{ id: string; nom: string }>(
            'SELECT id, nom FROM groupe WHERE org_id = $1 AND site_id = $2 AND archive_le IS NULL ORDER BY nom',
            [context.organizationId, context.siteId],
          )
        ).rows.map((row) => ({ id: row.id, name: row.nom }))
      : [];
    return {
      server: {
        id: context.serverId,
        version: EDGE_VERSION,
        contractVersion: validator.contractVersion,
        startedAt: toContractDate(startedAt),
        dataDirectory: config.dataDirectory,
      },
      organization: { id: context.organizationId, name: context.organizationName },
      site: { id: context.siteId, name: context.siteName, prefix: context.sitePrefix },
      groups,
      defaultGroupId: context.defaultGroupId,
      agentEndpoint: {
        port: ports.agent,
        addresses,
        urls: addresses.map((address) => `https://${address}:${ports.agent}/`),
      },
      trust: {
        authorityFingerprint: pki.authorityFingerprint,
        authorityExpiresAt: toContractDate(pki.authority.notAfter),
        serverCertificateExpiresAt: toContractDate(pki.serverCertificateNotAfter),
        serverNames: [...pki.coveredNames.dns, ...pki.coveredNames.ip],
      },
      database: {
        reachable,
        host: config.database.host,
        port: config.database.port,
        name: config.database.name,
        schema: config.database.schema,
        schemaVersion,
      },
      installations: {
        total: installations.length,
        active: installations.filter((item) => item.status === 'active').length,
        online: installations.filter((item) => item.state === 'online').length,
        revoked: installations.filter((item) => item.status === 'revoked').length,
      },
    };
  }

  /**
   * Crée un code d'enrôlement (15 min, usage unique) pour un groupe actif de l'organisation, éventuellement réservé à
   * un poste existant sans agent actif (réenrôlement, ADR 0016 O9). Le code n'est renvoyé qu'ici et jamais conservé.
   */
  async createInvitation(
    organizationId: string,
    groupId: string | undefined,
    assetId: string | undefined,
    traceId: string,
  ) {
    const { database, context, clock, pki, ports } = this.runtime;
    const targetGroup =
      groupId ??
      (assetId !== undefined
        ? await this.currentGroup(organizationId, assetId)
        : organizationId === context.organizationId
          ? context.defaultGroupId
          : undefined);
    if (targetGroup === undefined) {
      throw Problems.invalidRequest('/groupId est obligatoire pour cette organisation.');
    }
    const group = (
      await database.query<{ nom: string }>(
        `SELECT g.nom FROM groupe g
           JOIN site s ON s.org_id = g.org_id AND s.id = g.site_id
           JOIN organisation o ON o.id = g.org_id
          WHERE g.org_id = $1 AND g.id = $2 AND g.archive_le IS NULL AND s.archive_le IS NULL
            AND o.statut = 'active'`,
        [organizationId, targetGroup],
      )
    ).rows[0];
    if (group === undefined) {
      throw new ProblemException(404, 'GROUP_UNKNOWN', 'Groupe inconnu ou archivé');
    }
    if (assetId !== undefined) {
      const asset = (
        await database.query<{ cycle: string; actives: string }>(
          `SELECT b.cycle,
                  (SELECT count(*) FROM installation i
                    WHERE i.org_id = b.org_id AND i.bien_id = b.id AND i.statut = 'active') AS actives
             FROM bien b WHERE b.org_id = $1 AND b.id = $2`,
          [organizationId, assetId],
        )
      ).rows[0];
      if (asset === undefined) {
        throw new ProblemException(404, 'ASSET_UNKNOWN', 'Poste inconnu');
      }
      if (asset.cycle === 'retired') {
        throw Problems.conflict('ASSET_RETIRED', 'Un poste réformé ne peut pas être réenrôlé.');
      }
      if (Number(asset.actives) > 0) {
        throw Problems.conflict(
          'ASSET_ALREADY_ENROLLED',
          'Ce poste a déjà un agent actif : révoquez-le avant de créer un code de réenrôlement.',
        );
      }
    }
    const now = clock.now();
    const code = generateInvitationCode();
    const normalized = normalizeInvitationCode(code);
    if (normalized === null) {
      throw new Error('Code généré non conforme.');
    }
    const invitationId = randomUUID();
    const expiresAt = new Date(now.getTime() + INVITATION_LIFETIME_MS);
    await database.transaction(async (client) => {
      await client.query(
        'INSERT INTO invitation (org_id, id, groupe_id, empreinte, expire_le, bien_cible) VALUES ($1, $2, $3, $4, $5, $6)',
        [
          organizationId,
          invitationId,
          targetGroup,
          invitationDigest(normalized),
          expiresAt,
          assetId ?? null,
        ],
      );
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'code d enrolement cree',
        result: `invitation ${invitationId}, groupe ${group.nom}${assetId === undefined ? '' : `, poste ${assetId}`}, expire ${toContractDate(expiresAt)}`,
        correlation: traceId,
      });
    });
    const addresses = lanAddresses(pki.coveredNames);
    return {
      invitationId,
      oneTimeCode: code,
      expiresAt: toContractDate(expiresAt),
      organizationId,
      groupId: targetGroup,
      groupName: group.nom,
      ...(assetId === undefined ? {} : { assetId }),
      serverUrls: addresses.map((address) => `https://${address}:${ports.agent}/`),
      authorityFingerprint: pki.authorityFingerprint,
    };
  }

  async listInstallations(organizationId: string): Promise<InstallationSummary[]> {
    const { database } = this.runtime;
    const rows = await database.query<InstallationRow>(`${INSTALLATIONS_QUERY} ORDER BY b.numero`, [
      organizationId,
    ]);
    return rows.rows.map((row) => this.summarize(row));
  }

  /** Fiche d'un poste : synthèse, dernier inventaire, dernière valeur de chaque mesure. */
  async installationDetail(organizationId: string, installationId: string) {
    const { database } = this.runtime;
    const row = (
      await database.query<InstallationRow>(`${INSTALLATIONS_QUERY} AND i.id = $2`, [
        organizationId,
        installationId,
      ])
    ).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'INSTALLATION_UNKNOWN', 'Installation inconnue');
    }
    const inventory = (
      await database.query<{
        id: string;
        releve_le: Date;
        couverture: string;
        nom_hote: string | null;
      }>(
        `SELECT id, releve_le, couverture, nom_hote FROM inventaire
          WHERE org_id = $1 AND installation_id = $2 ORDER BY releve_le DESC, id LIMIT 1`,
        [organizationId, installationId],
      )
    ).rows[0];

    let inventoryBody = null;
    if (inventory !== undefined) {
      const [components, interfaces, software] = await Promise.all([
        database.query<{
          type: string;
          modele: string | null;
          serie: string | null;
          qualite: string;
          attributs: Record<string, string>;
        }>(
          'SELECT type, modele, serie, qualite, attributs FROM composant WHERE org_id = $1 AND inventaire_id = $2 ORDER BY type, repere',
          [organizationId, inventory.id],
        ),
        database.query<{ repere: string; mac: string | null; adresses: string[]; etat: string }>(
          'SELECT repere, mac, adresses, etat FROM interface_reseau WHERE org_id = $1 AND inventaire_id = $2 ORDER BY repere',
          [organizationId, inventory.id],
        ),
        database.query<{ nom: string; version: string | null; categorie: string }>(
          'SELECT nom, version, categorie FROM logiciel WHERE org_id = $1 AND inventaire_id = $2 ORDER BY categorie, nom',
          [organizationId, inventory.id],
        ),
      ]);
      inventoryBody = {
        observedAt: toContractDate(inventory.releve_le),
        coverage: inventory.couverture,
        hostName: inventory.nom_hote,
        components: components.rows.map((item) => ({
          kind: item.type,
          model: item.modele,
          serial: item.serie,
          health: item.qualite,
          attributes: item.attributs,
        })),
        networkInterfaces: interfaces.rows.map((item) => ({
          name: item.repere,
          mac: item.mac,
          addresses: item.adresses,
          health: item.etat,
        })),
        software: software.rows.map((item) => ({
          kind: item.categorie,
          name: item.nom,
          version: item.version,
        })),
      };
    }

    const measurements = await database.query<{
      indicateur: string;
      composant_ref: string;
      unite: string;
      mesure_le: Date;
      valeur: number | null;
      qualite: string;
    }>(
      `SELECT DISTINCT ON (s.id) s.indicateur, s.composant_ref, s.unite, o.mesure_le, o.valeur, o.qualite
         FROM serie s
         JOIN observation o ON o.org_id = s.org_id AND o.serie_id = s.id
        WHERE s.org_id = $1 AND s.installation_id = $2
        ORDER BY s.id, o.mesure_le DESC, o.rang DESC`,
      [organizationId, installationId],
    );

    return {
      installation: this.summarize(row),
      inventory: inventoryBody,
      latestMeasurements: measurements.rows
        .map((item) => ({
          metric: item.indicateur,
          component: item.composant_ref,
          unit: item.unite,
          measuredAt: toContractDate(item.mesure_le),
          quality: item.qualite,
          value: item.valeur,
        }))
        .sort((left, right) =>
          left.metric === right.metric
            ? left.component.localeCompare(right.component)
            : left.metric.localeCompare(right.metric),
        ),
    };
  }

  /** Révocation d'une installation (voir revokeInstallation). */
  async revoke(organizationId: string, installationId: string, reason: string, traceId: string) {
    const { database, clock } = this.runtime;
    const now = clock.now();
    return database.transaction(async (client) => {
      await revokeInstallation(client, organizationId, installationId, now, reason, traceId);
      return { id: installationId, status: 'revoked', recordedAt: toContractDate(now) };
    });
  }

  private async currentGroup(organizationId: string, assetId: string): Promise<string | undefined> {
    const row = (
      await this.runtime.database.query<{ groupe_id: string }>(
        'SELECT groupe_id FROM affectation WHERE org_id = $1 AND bien_id = $2 AND fin IS NULL',
        [organizationId, assetId],
      )
    ).rows[0];
    return row?.groupe_id;
  }

  private summarize(row: InstallationRow): InstallationSummary {
    const now = this.runtime.clock.now().getTime();
    let state: InstallationState;
    if (row.statut === 'revoked') {
      state = 'revoked';
    } else if (row.statut === 'retired') {
      state = 'retired';
    } else {
      state = presenceOf(row, new Date(now));
    }
    return {
      installationId: row.id,
      assetId: row.bien_id,
      assetNumber: row.numero,
      assetName: row.nom,
      serialNumber: row.serie,
      groupName: row.groupe ?? '',
      status: row.statut,
      state,
      agentVersion: row.version,
      enrolledAt: toContractDate(row.installe_le),
      lastSeenAt: row.derniere_vie === null ? null : toContractDate(row.derniere_vie),
      certificateExpiresAt: row.cert_exp === null ? null : toContractDate(row.cert_exp),
      lastInventoryAt: row.last_inventory === null ? null : toContractDate(row.last_inventory),
      lastBatchAt: row.last_batch === null ? null : toContractDate(row.last_batch),
      announcedAt:
        row.annonce_le === null || (state !== 'suspended' && state !== 'shutdown')
          ? null
          : toContractDate(row.annonce_le),
      health:
        Number(row.critiques) > 0
          ? 'critical'
          : Number(row.incidents_actifs) > 0
            ? 'warning'
            : 'normal',
      activeIncidents: Number(row.incidents_actifs),
    };
  }
}

/**
 * Révocation d'une installation : installation révoquée, certificats marqués révoqués, demande close, présence hors
 * ligne. Refus immédiat des opérations suivantes de l'agent (401 AGENT_REVOKED). Idempotente. Utilisée par la
 * révocation explicite et par la réforme d'un poste (ADR 0016, O6).
 */
export async function revokeInstallation(
  client: Queryable,
  organizationId: string,
  installationId: string,
  now: Date,
  reason: string,
  traceId: string,
): Promise<void> {
  const current = (
    await client.query<{ statut: string; demande_id: string }>(
      'SELECT statut, demande_id FROM installation WHERE org_id = $1 AND id = $2 FOR UPDATE',
      [organizationId, installationId],
    )
  ).rows[0];
  if (current === undefined) {
    throw new ProblemException(404, 'INSTALLATION_UNKNOWN', 'Installation inconnue');
  }
  if (current.statut !== 'active') {
    return;
  }
  await client.query("UPDATE installation SET statut = 'revoked' WHERE org_id = $1 AND id = $2", [
    organizationId,
    installationId,
  ]);
  await client.query(
    'UPDATE certificat SET revoque_le = $3 WHERE org_id = $1 AND installation_id = $2 AND revoque_le IS NULL',
    [organizationId, installationId, now],
  );
  await client.query("UPDATE demande SET statut = 'revoked' WHERE org_id = $1 AND id = $2", [
    organizationId,
    current.demande_id,
  ]);
  await client.query(
    "UPDATE presence SET etat = 'offline' WHERE org_id = $1 AND installation_id = $2",
    [organizationId, installationId],
  );
  await audit(client, {
    at: now,
    category: 'administration',
    action: 'installation revoquee',
    result: `installation ${installationId} : ${reason}`,
    author: installationId,
    correlation: traceId,
  });
}

/** Vérifie un identifiant UUID reçu dans un chemin. */
export function requireUuid(value: string): string {
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)) {
    throw Problems.notFound();
  }
  return value.toLowerCase();
}
