import type { EdgeContext, PolicyParameters } from '../bootstrap/edge-context';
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

/** Lit la politique active ; son absence est une incohérence (créée au démarrage). */
export async function readActivePolicy(
  client: Queryable,
  context: EdgeContext,
): Promise<ActivePolicy> {
  const result = await client.query<{ id: string; version: string; parametres: PolicyParameters }>(
    'SELECT id, version, parametres FROM politique WHERE org_id = $1 AND perimetre_id = $2 AND active',
    [context.organizationId, context.perimeterId],
  );
  const row = result.rows[0];
  if (row === undefined) {
    throw new Error('Aucune politique active : le contexte du serveur est incomplet.');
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
