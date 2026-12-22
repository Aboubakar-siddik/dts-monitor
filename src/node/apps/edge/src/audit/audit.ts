import { randomUUID } from 'node:crypto';
import type { Queryable } from '../database/database';

/** Entrée du journal d'instance : jamais de code d'enrôlement, de preuve, de clé ni de contenu de lot. */
export interface AuditEntry {
  readonly at: Date;
  readonly category: 'enrolement' | 'identite' | 'administration' | 'politique';
  readonly action: string;
  readonly result: string;
  /** Installation ou acteur concerné, s'il est connu. */
  readonly author?: string | null;
  /** Identifiant de corrélation (traceId de la requête). */
  readonly correlation: string;
}

/** Ajoute une entrée au journal d'instance. */
export async function audit(client: Queryable, entry: AuditEntry): Promise<void> {
  await client.query(
    'INSERT INTO audit_instance (id, date_action, auteur_ref, categorie, action, resultat, correlation) VALUES ($1, $2, $3, $4, $5, $6, $7)',
    [
      randomUUID(),
      entry.at,
      entry.author ?? null,
      entry.category,
      entry.action.slice(0, 120),
      entry.result.slice(0, 240),
      entry.correlation,
    ],
  );
}
