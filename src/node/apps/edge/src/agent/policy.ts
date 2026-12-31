import type { PolicyParameters } from '../bootstrap/organization-setup';
import type { Queryable } from '../database/database';

/** Politique active du périmètre de l'organisation. */
export interface ActivePolicy {
  readonly id: string;
  readonly revision: number;
  readonly parameters: PolicyParameters;
}

/** Politique au format du contrat (CollectionPolicy). */
export interface CollectionPolicyBody {
  revision: number;
  heartbeatSeconds: number;
  sampleSeconds: number;
  inventoryHours: number;
}

/**
 * Lit la politique active du périmètre de l'organisation ; son absence est une incohérence (créée avec
 * l'organisation, ADR 0016).
 */
export async function readActivePolicy(
  client: Queryable,
  organizationId: string,
): Promise<ActivePolicy> {
  const result = await client.query<{ id: string; version: string; parametres: PolicyParameters }>(
    `SELECT p.id, p.version, p.parametres
       FROM politique p
       JOIN perimetre pe ON pe.org_id = p.org_id AND pe.id = p.perimetre_id
      WHERE p.org_id = $1 AND pe.nature = 'organisation' AND pe.cible_ref = $1 AND p.active`,
    [organizationId],
  );
  const row = result.rows[0];
  if (row === undefined) {
    throw new Error(`Aucune politique active pour l'organisation ${organizationId}.`);
  }
  return { id: row.id, revision: Number(row.version), parameters: row.parametres };
}

/** Convertit une politique au format du contrat. */
export function toCollectionPolicy(policy: ActivePolicy): CollectionPolicyBody {
  return {
    revision: policy.revision,
    heartbeatSeconds: policy.parameters.heartbeatSeconds,
    sampleSeconds: policy.parameters.sampleSeconds,
    inventoryHours: policy.parameters.inventoryHours,
  };
}

/** Seuil de présence : trois signes de vie manqués, borné aux limites du modèle (30 s à 24 h). */
export function presenceThresholdSeconds(policy: ActivePolicy): number {
  return Math.min(86_400, Math.max(30, policy.parameters.heartbeatSeconds * 3));
}
