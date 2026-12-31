import { randomUUID } from 'node:crypto';
import { insertDefaultRules } from '../alerts/rules';
import type { Database, Queryable } from '../database/database';

/** Politique initiale (révision 1) : identique à la politique locale de l'agent (30 s, 60 s, 24 h). */
export const INITIAL_POLICY = {
  heartbeatSeconds: 30,
  sampleSeconds: 60,
  inventoryHours: 24,
} as const;

/** Paramètres d'une politique de collecte. */
export interface PolicyParameters {
  heartbeatSeconds: number;
  sampleSeconds: number;
  inventoryHours: number;
}

/**
 * Prépare une organisation pour la supervision : périmètre de l'organisation, politique de collecte révision 1 et
 * règles d'alerte du catalogue (ADR 0016, O1). Idempotent : ne crée que ce qui manque. Renvoie le périmètre.
 */
export async function provisionOrganization(
  client: Queryable,
  organizationId: string,
  now: Date,
): Promise<string> {
  let perimeter = (
    await client.query<{ id: string }>(
      "SELECT id FROM perimetre WHERE org_id = $1 AND nature = 'organisation' AND cible_ref = $1",
      [organizationId],
    )
  ).rows[0];
  if (perimeter === undefined) {
    perimeter = { id: randomUUID() };
    await client.query(
      "INSERT INTO perimetre (org_id, id, nature, cible_ref) VALUES ($1, $2, 'organisation', $1)",
      [organizationId, perimeter.id],
    );
  }
  const policy = await client.query(
    'SELECT 1 FROM politique WHERE org_id = $1 AND perimetre_id = $2 AND active',
    [organizationId, perimeter.id],
  );
  if (policy.rowCount === 0) {
    await client.query(
      'INSERT INTO politique (org_id, id, perimetre_id, version, parametres, active, cree_le) VALUES ($1, $2, $3, 1, $4, true, $5)',
      [organizationId, randomUUID(), perimeter.id, JSON.stringify(INITIAL_POLICY), now],
    );
  }
  await insertDefaultRules(client, organizationId, perimeter.id, now);
  return perimeter.id;
}

/** Prépare toutes les organisations du serveur au démarrage (sous verrou consultatif). */
export async function provisionAllOrganizations(database: Database, now: Date): Promise<void> {
  await database.transaction(async (client) => {
    await client.query('SELECT pg_advisory_xact_lock(72115004)');
    const organizations = await client.query<{ id: string }>(
      'SELECT id FROM organisation ORDER BY cree_le, id',
    );
    for (const organization of organizations.rows) {
      await provisionOrganization(client, organization.id, now);
    }
  });
}

/** Organisations actives, dans l'ordre de création (traitements périodiques). */
export async function activeOrganizationIds(client: Queryable): Promise<string[]> {
  const rows = await client.query<{ id: string }>(
    "SELECT id FROM organisation WHERE statut = 'active' ORDER BY cree_le, id",
  );
  return rows.rows.map((row) => row.id);
}
