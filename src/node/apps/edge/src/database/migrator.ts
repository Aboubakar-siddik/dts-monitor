import { createHash } from 'node:crypto';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { Client } from 'pg';
import type { DatabaseConfig } from '../config/edge-config';
import { locateResource } from '../common/resources';

/** Migration lue sur disque. */
export interface MigrationFile {
  readonly version: number;
  readonly name: string;
  readonly sql: string;
  readonly digest: Buffer;
}

/** Résultat de l'application des migrations. */
export interface MigrationReport {
  readonly applied: readonly string[];
  readonly currentVersion: number;
}

/** Erreur bloquante : la base ne correspond pas aux migrations livrées. */
export class MigrationError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'MigrationError';
  }
}

const FILE_PATTERN = /^(\d{4})_([a-z0-9_]+)\.sql$/;
const LOCK_CLASS = 72_115_001;

/** Dossier des migrations : `resources/migrations` (distribution) ou `database/edge/migrations` (dépôt). */
export function defaultMigrationsDirectory(): string {
  return locateResource('migrations', 'database/edge/migrations');
}

/** Lit les migrations `NNNN_nom.sql`, triées ; fins de ligne normalisées avant le calcul de l'empreinte. */
export function readMigrations(directory: string): MigrationFile[] {
  const files = readdirSync(directory)
    .filter((name) => FILE_PATTERN.test(name))
    .sort();
  const migrations = files.map((file) => {
    const match = FILE_PATTERN.exec(file);
    const sql = readFileSync(join(directory, file), 'utf8').replaceAll('\r\n', '\n');
    return {
      version: Number(match?.[1]),
      name: match?.[2] ?? file,
      sql,
      digest: createHash('sha256').update(sql, 'utf8').digest(),
    };
  });
  migrations.forEach((migration, index) => {
    if (migration.version !== index + 1) {
      throw new MigrationError(`Numérotation des migrations discontinue à ${migration.version}.`);
    }
  });
  return migrations;
}

/**
 * Applique les migrations manquantes avec le rôle propriétaire, chacune dans sa transaction, sous verrou consultatif
 * (deux démarrages simultanés ne migrent pas deux fois). Une migration déjà appliquée puis modifiée, ou une base plus
 * récente que le serveur, arrête le démarrage. Les droits du rôle applicatif sont ensuite (ré)accordés.
 */
export async function migrate(
  config: DatabaseConfig,
  directory = defaultMigrationsDirectory(),
): Promise<MigrationReport> {
  const migrations = readMigrations(directory);
  const schema = quoteIdentifier(config.schema);
  const appRole = quoteIdentifier(config.app.user);
  const client = new Client({
    host: config.host,
    port: config.port,
    database: config.name,
    user: config.owner.user,
    password: config.owner.password,
    application_name: 'dts-monitor-edge-migrations',
    connectionTimeoutMillis: 5_000,
  });
  await client.connect();
  try {
    await client.query('SELECT pg_advisory_lock($1, hashtext($2))', [LOCK_CLASS, config.schema]);
    try {
      await client.query(`CREATE SCHEMA IF NOT EXISTS ${schema}`);
      await client.query(`REVOKE ALL ON SCHEMA ${schema} FROM PUBLIC`);
      await client.query(
        `CREATE TABLE IF NOT EXISTS ${schema}.version_schema (
           version integer PRIMARY KEY CHECK (version >= 1),
           nom text NOT NULL,
           empreinte bytea NOT NULL CHECK (length(empreinte) = 32),
           applique_le timestamptz NOT NULL DEFAULT now()
         )`,
      );
      const applied = await client.query<{ version: number; empreinte: Buffer }>(
        `SELECT version, empreinte FROM ${schema}.version_schema ORDER BY version`,
      );
      for (const row of applied.rows) {
        const known = migrations[row.version - 1];
        if (known === undefined) {
          throw new MigrationError(
            `La base est en version ${row.version}, plus récente que ce serveur (${migrations.length}).`,
          );
        }
        if (!known.digest.equals(row.empreinte)) {
          throw new MigrationError(
            `La migration ${row.version} a été modifiée après son application.`,
          );
        }
      }

      const done: string[] = [];
      for (const migration of migrations.slice(applied.rows.length)) {
        await client.query('BEGIN');
        try {
          await client.query(`SET LOCAL search_path TO ${schema}`);
          await client.query(migration.sql);
          await client.query(
            `INSERT INTO ${schema}.version_schema (version, nom, empreinte) VALUES ($1, $2, $3)`,
            [migration.version, migration.name, migration.digest],
          );
          await client.query('COMMIT');
        } catch (error) {
          await client.query('ROLLBACK').catch(() => undefined);
          throw new MigrationError(
            `Échec de la migration ${migration.version} (${migration.name}) : ${(error as Error).message}`,
          );
        }
        done.push(`${String(migration.version).padStart(4, '0')}_${migration.name}`);
      }

      await client.query(`GRANT USAGE ON SCHEMA ${schema} TO ${appRole}`);
      await client.query(
        `GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA ${schema} TO ${appRole}`,
      );
      await client.query(
        `REVOKE INSERT, UPDATE, DELETE ON ${schema}.version_schema FROM ${appRole}`,
      );
      return { applied: done, currentVersion: migrations.length };
    } finally {
      await client.query('SELECT pg_advisory_unlock($1, hashtext($2))', [
        LOCK_CLASS,
        config.schema,
      ]);
    }
  } finally {
    await client.end();
  }
}

/** Version de schéma appliquée, lue avec le rôle applicatif. */
export async function readSchemaVersion(
  query: (text: string) => Promise<{ rows: { version: number | null }[] }>,
): Promise<number> {
  const result = await query('SELECT max(version) AS version FROM version_schema');
  return result.rows[0]?.version ?? 0;
}

function quoteIdentifier(identifier: string): string {
  if (!/^[a-z_][a-z0-9_]{0,62}$/.test(identifier)) {
    throw new MigrationError(`Identifiant SQL refusé : ${identifier}.`);
  }
  return `"${identifier}"`;
}
