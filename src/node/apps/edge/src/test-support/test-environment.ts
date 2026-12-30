import { randomBytes } from 'node:crypto';
import { existsSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { Client } from 'pg';
import { Clock } from '../common/clock';
import type { EdgeConfig } from '../config/edge-config';
import type { ServerNames } from '../pki/network-names';

/** Horloge pilotée par les tests ; démarre une heure avant l'heure réelle (TLS vérifie les dates en temps réel). */
export class TestClock extends Clock {
  private current: number;

  constructor(start = Date.now() - 3_600_000) {
    super();
    this.current = start;
  }

  now(): Date {
    return new Date(this.current);
  }

  advance(milliseconds: number): void {
    this.current += milliseconds;
  }
}

/** Noms fixes du certificat serveur pendant les tests. */
export const TEST_SERVER_NAMES = (): ServerNames => ({ dns: ['localhost'], ip: ['127.0.0.1'] });

/** Charge le fichier .env du dépôt (mots de passe des rôles PostgreSQL de développement), s'il existe. */
export function loadRepositoryEnv(): void {
  let directory = resolve(__dirname);
  for (let depth = 0; depth < 8; depth += 1) {
    const candidate = join(directory, '.env');
    if (existsSync(candidate) && existsSync(join(directory, 'DtsMonitor.slnx'))) {
      process.loadEnvFile(candidate);
      return;
    }
    directory = resolve(directory, '..');
  }
}

loadRepositoryEnv();

/** Indique si la base de développement est configurée (sinon les tests d'intégration sont ignorés, avec message). */
export const databaseConfigured =
  typeof process.env.DTS_MONITOR_DB_OWNER_PASSWORD === 'string' &&
  typeof process.env.DTS_MONITOR_DB_APP_PASSWORD === 'string';

/** Environnement isolé : schéma PostgreSQL unique et dossier de données temporaire, supprimés à la fin. */
export interface TestEnvironment {
  readonly config: EdgeConfig;
  dispose(): Promise<void>;
}

export function createTestEnvironment(): TestEnvironment {
  const schema = `edge_test_${randomBytes(6).toString('hex')}`;
  const dataDirectory = mkdtempSync(join(tmpdir(), 'dts-edge-test-'));
  const config: EdgeConfig = {
    dataDirectory,
    database: {
      host: process.env.DTS_MONITOR_DB_HOST ?? '127.0.0.1',
      port: Number(
        process.env.DTS_MONITOR_DB_PORT ?? process.env.DTS_MONITOR_DB_LOCAL_PORT ?? 5432,
      ),
      name: process.env.DTS_MONITOR_DB_NAME ?? 'dts_monitor_dev',
      schema,
      owner: {
        user: process.env.DTS_MONITOR_DB_OWNER_USER ?? 'dts_monitor_owner',
        password: process.env.DTS_MONITOR_DB_OWNER_PASSWORD ?? '',
      },
      app: {
        user: process.env.DTS_MONITOR_DB_APP_USER ?? 'dts_monitor_app',
        password: process.env.DTS_MONITOR_DB_APP_PASSWORD ?? '',
      },
    },
    agentEndpoint: { host: '127.0.0.1', port: 0 },
    adminEndpoint: { port: 0 },
    history: { retentionDays: 30 },
  };
  return {
    config,
    dispose: async () => {
      await dropSchema(config);
      rmSync(dataDirectory, { recursive: true, force: true });
    },
  };
}

/** Supprime le schéma de test avec le rôle propriétaire. */
export async function dropSchema(config: EdgeConfig): Promise<void> {
  const client = new Client({
    host: config.database.host,
    port: config.database.port,
    database: config.database.name,
    user: config.database.owner.user,
    password: config.database.owner.password,
  });
  await client.connect();
  try {
    await client.query(`DROP SCHEMA IF EXISTS "${config.database.schema}" CASCADE`);
  } finally {
    await client.end();
  }
}

/** Exécute une requête de contrôle avec le rôle propriétaire dans le schéma de test. */
export async function ownerQuery<Row extends Record<string, unknown>>(
  config: EdgeConfig,
  text: string,
  values: unknown[] = [],
): Promise<Row[]> {
  const client = new Client({
    host: config.database.host,
    port: config.database.port,
    database: config.database.name,
    user: config.database.owner.user,
    password: config.database.owner.password,
    options: `-c search_path=${config.database.schema}`,
  });
  await client.connect();
  try {
    return (await client.query<Row>(text, values)).rows;
  } finally {
    await client.end();
  }
}
