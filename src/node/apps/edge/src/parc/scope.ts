import { ProblemException, Problems } from '../common/problem';
import type { Queryable } from '../database/database';
import type { EdgeRuntime } from '../runtime';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Organisation visée par une requête d'administration. */
export interface OrganizationScope {
  readonly id: string;
  readonly name: string;
  readonly active: boolean;
}

/**
 * Organisation de l'en-tête `X-Organization-Id` (ADR 0016, O1), ou organisation principale du serveur si l'en-tête
 * est absent (compatibilité du gestionnaire 0.5.x). Une organisation inconnue donne 404.
 */
export async function resolveOrganization(
  runtime: EdgeRuntime,
  header: string | string[] | undefined,
): Promise<OrganizationScope> {
  const value = Array.isArray(header) ? header[0] : header;
  const id =
    value === undefined || value.trim().length === 0
      ? runtime.context.organizationId
      : value.trim();
  if (!UUID.test(id)) {
    throw Problems.invalidRequest('X-Organization-Id doit être un UUID.');
  }
  const row = (
    await runtime.database.query<{ id: string; nom: string; statut: string }>(
      'SELECT id, nom, statut FROM organisation WHERE id = $1',
      [id.toLowerCase()],
    )
  ).rows[0];
  if (row === undefined) {
    throw new ProblemException(404, 'ORGANIZATION_UNKNOWN', 'Organisation inconnue');
  }
  return { id: row.id, name: row.nom, active: row.statut === 'active' };
}

/** Refuse une écriture dans une organisation archivée. */
export function requireActive(scope: OrganizationScope): void {
  if (!scope.active) {
    throw Problems.conflict(
      'ORGANIZATION_ARCHIVED',
      'Organisation archivée : restaurez-la avant de la modifier.',
    );
  }
}

/** Révision attendue lue dans `If-Match: "n"` (428 si absent, 400 si mal formé). */
export function expectedRevision(ifMatch: string | undefined): number {
  if (ifMatch === undefined) {
    throw new ProblemException(428, 'PRECONDITION_REQUIRED', 'En-tête If-Match requis');
  }
  const match = /^"(\d{1,15})"$/.exec(ifMatch.trim());
  if (match === null) {
    throw Problems.invalidRequest(
      'If-Match doit contenir la révision entre guillemets, par exemple "3".',
    );
  }
  return Number(match[1]);
}

/** 412 si la révision actuelle n'est pas celle attendue. */
export function checkRevision(current: number | string, expected: number, what: string): void {
  if (Number(current) !== expected) {
    throw new ProblemException(
      412,
      'PRECONDITION_FAILED',
      `${what} modifié entre-temps`,
      `Révision actuelle : ${Number(current)}.`,
    );
  }
}

/** Vérifie un identifiant UUID reçu dans un corps ou une requête. */
export function isUuid(value: unknown): value is string {
  return typeof value === 'string' && UUID.test(value);
}

/** Invalide les codes d'enrôlement en attente qui visent des groupes archivés ou retirés (ADR 0016, O3). */
export async function expirePendingInvitations(
  client: Queryable,
  organizationId: string,
  groupIds: readonly string[] | 'all',
  now: Date,
): Promise<void> {
  if (groupIds === 'all') {
    await client.query(
      'UPDATE invitation SET expire_le = $2 WHERE org_id = $1 AND consommee_le IS NULL AND expire_le > $2',
      [organizationId, now],
    );
    return;
  }
  if (groupIds.length === 0) {
    return;
  }
  await client.query(
    `UPDATE invitation SET expire_le = $3
      WHERE org_id = $1 AND groupe_id = ANY($2::uuid[]) AND consommee_le IS NULL AND expire_le > $3`,
    [organizationId, groupIds, now],
  );
}
