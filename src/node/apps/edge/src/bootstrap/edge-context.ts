import { randomBytes, randomUUID } from 'node:crypto';
import { existsSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import type { Database } from '../database/database';
import { EDGE_VERSION } from '../version';
import { provisionOrganization } from './organization-setup';

export { INITIAL_POLICY, type PolicyParameters } from './organization-setup';

/**
 * Contexte de démarrage : le serveur et son organisation principale (la plus ancienne), avec un site et un groupe par
 * défaut. Les autres organisations (ADR 0016, O1) sont adressées explicitement par l'API d'administration.
 */
export interface EdgeContext {
  readonly serverId: string;
  readonly organizationId: string;
  readonly organizationName: string;
  readonly siteId: string;
  readonly siteName: string;
  readonly sitePrefix: string;
  readonly defaultGroupId: string;
  readonly perimeterId: string;
}

/** Nom du fichier du jeton d'administration locale. */
export const ADMIN_TOKEN_FILE = 'admin-token';

/**
 * Crée au premier démarrage le serveur, l'organisation, le site (préfixe DTS), le groupe « Postes », le périmètre
 * de l'organisation et la politique révision 1 ; les relit ensuite. Idempotent et protégé par verrou consultatif.
 */
export async function ensureEdgeContext(database: Database, now: Date): Promise<EdgeContext> {
  return database.transaction(async (client) => {
    await client.query('SELECT pg_advisory_xact_lock(72115002)');
    const mode = process.platform === 'win32' ? 'windows' : 'linux';

    let server = (
      await client.query<{ id: string; version: string }>(
        "SELECT id, version FROM serveur WHERE statut = 'active' ORDER BY installe_le LIMIT 1",
      )
    ).rows[0];
    if (server === undefined) {
      server = { id: randomUUID(), version: EDGE_VERSION };
      await client.query(
        "INSERT INTO serveur (id, version, mode, installe_le, statut) VALUES ($1, $2, $3, $4, 'active')",
        [server.id, EDGE_VERSION, mode, now],
      );
    } else if (server.version !== EDGE_VERSION) {
      await client.query('UPDATE serveur SET version = $2, mode = $3 WHERE id = $1', [
        server.id,
        EDGE_VERSION,
        mode,
      ]);
    }

    let organization = (
      await client.query<{ id: string; nom: string }>(
        "SELECT id, nom FROM organisation WHERE statut = 'active' ORDER BY cree_le, id LIMIT 1",
      )
    ).rows[0];
    if (organization === undefined) {
      organization = { id: randomUUID(), nom: 'Mon organisation' };
      await client.query(
        "INSERT INTO organisation (id, nom, statut, cree_le) VALUES ($1, $2, 'active', $3)",
        [organization.id, organization.nom, now],
      );
    }
    const orgId = organization.id;

    let site = (
      await client.query<{ id: string; nom: string; prefixe: string }>(
        'SELECT id, nom, prefixe FROM site WHERE org_id = $1 AND serveur_id = $2 AND archive_le IS NULL ORDER BY prefixe LIMIT 1',
        [orgId, server.id],
      )
    ).rows[0];
    if (site === undefined) {
      site = { id: randomUUID(), nom: 'Site principal', prefixe: 'DTS' };
      await client.query(
        'INSERT INTO site (org_id, id, serveur_id, prefixe, nom, fuseau) VALUES ($1, $2, $3, $4, $5, $6)',
        [orgId, site.id, server.id, site.prefixe, site.nom, localTimeZone()],
      );
    }

    let group = (
      await client.query<{ id: string }>(
        'SELECT id FROM groupe WHERE org_id = $1 AND site_id = $2 AND archive_le IS NULL ORDER BY nom LIMIT 1',
        [orgId, site.id],
      )
    ).rows[0];
    if (group === undefined) {
      group = { id: randomUUID() };
      await client.query('INSERT INTO groupe (org_id, id, site_id, nom) VALUES ($1, $2, $3, $4)', [
        orgId,
        group.id,
        site.id,
        'Postes',
      ]);
    }

    const perimeterId = await provisionOrganization(client, orgId, now);

    return {
      serverId: server.id,
      organizationId: orgId,
      organizationName: organization.nom,
      siteId: site.id,
      siteName: site.nom,
      sitePrefix: site.prefixe,
      defaultGroupId: group.id,
      perimeterId,
    };
  });
}

/**
 * Lit le jeton d'administration locale, ou le crée (256 bits aléatoires, base64url). Sur Windows, l'installateur
 * restreint le dossier de données aux Administrateurs et au compte du service ; ailleurs, le fichier est en 0600.
 */
export function ensureAdminToken(dataDirectory: string): string {
  const path = join(dataDirectory, ADMIN_TOKEN_FILE);
  if (existsSync(path)) {
    const token = readFileSync(path, 'utf8').trim();
    if (/^[A-Za-z0-9_-]{43}$/.test(token)) {
      return token;
    }
  }
  const token = randomBytes(32).toString('base64url');
  const temporary = `${path}.${process.pid}.tmp`;
  writeFileSync(temporary, token, { encoding: 'utf8', mode: 0o600 });
  renameSync(temporary, path);
  return token;
}

function localTimeZone(): string {
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  return zone.length > 0 && zone.length <= 64 ? zone : 'UTC';
}
