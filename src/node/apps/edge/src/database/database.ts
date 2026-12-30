import { Pool, type PoolClient, type QueryResultRow } from 'pg';
import type { DatabaseConfig } from '../config/edge-config';

/** Exécuteur de requêtes : le pool ou une connexion en transaction. */
export interface Queryable {
  query<Row extends QueryResultRow = QueryResultRow>(
    text: string,
    values?: readonly unknown[],
  ): Promise<{ rows: Row[]; rowCount: number | null }>;
}

/** Codes SQLSTATE utiles. */
export const SqlState = {
  uniqueViolation: '23505',
  serializationFailure: '40001',
  deadlockDetected: '40P01',
} as const;

/** Indique si une erreur PostgreSQL porte le code donné. */
export function hasSqlState(error: unknown, code: string): boolean {
  return typeof error === 'object' && error !== null && (error as { code?: unknown }).code === code;
}

/** Indique si une erreur PostgreSQL est une violation de contrainte d'intégrité (classe 23). */
export function isIntegrityViolation(error: unknown): boolean {
  const code =
    typeof error === 'object' && error !== null ? (error as { code?: unknown }).code : undefined;
  return typeof code === 'string' && code.startsWith('23');
}

/**
 * Accès PostgreSQL du serveur local, avec le rôle applicatif (droits de lecture et d'écriture sur le schéma, sans
 * droit de modifier sa structure). Le chemin de recherche est fixé au schéma du serveur pour chaque connexion.
 */
export class Database implements Queryable {
  private readonly pool: Pool;

  constructor(config: DatabaseConfig, applicationName = 'dts-monitor-edge') {
    this.pool = new Pool({
      host: config.host,
      port: config.port,
      database: config.name,
      user: config.app.user,
      password: config.app.password,
      application_name: applicationName,
      max: 10,
      idleTimeoutMillis: 30_000,
      connectionTimeoutMillis: 5_000,
      statement_timeout: 15_000,
      options: `-c search_path=${config.schema}`,
    });
    // Une connexion inactive perdue (redémarrage de PostgreSQL) ne doit pas arrêter le processus.
    this.pool.on('error', () => undefined);
  }

  query<Row extends QueryResultRow = QueryResultRow>(
    text: string,
    values?: readonly unknown[],
  ): Promise<{ rows: Row[]; rowCount: number | null }> {
    return this.pool.query<Row>(text, values as unknown[] | undefined);
  }

  /** Exécute une fonction dans une transaction ; annulée si la fonction échoue. */
  async transaction<T>(work: (client: Queryable) => Promise<T>): Promise<T> {
    const client: PoolClient = await this.pool.connect();
    try {
      await client.query('BEGIN');
      const result = await work({
        query: <Row extends QueryResultRow>(text: string, values?: readonly unknown[]) =>
          client.query<Row>(text, values as unknown[] | undefined),
      });
      await client.query('COMMIT');
      return result;
    } catch (error) {
      await client.query('ROLLBACK').catch(() => undefined);
      throw error;
    } finally {
      client.release();
    }
  }

  /** Vérifie que la base répond. */
  async ping(): Promise<boolean> {
    try {
      await this.pool.query('SELECT 1');
      return true;
    } catch {
      return false;
    }
  }

  async close(): Promise<void> {
    await this.pool.end();
  }
}
