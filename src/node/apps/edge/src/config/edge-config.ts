import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

/** Identifiants d'un rôle PostgreSQL. */
export interface DatabaseRole {
  readonly user: string;
  readonly password: string;
}

/** Connexion à PostgreSQL : le rôle propriétaire applique les migrations, le rôle applicatif sert les requêtes. */
export interface DatabaseConfig {
  readonly host: string;
  readonly port: number;
  readonly name: string;
  /** Schéma dédié au serveur local (créé par les migrations). */
  readonly schema: string;
  readonly owner: DatabaseRole;
  readonly app: DatabaseRole;
}

/** Configuration complète du serveur local. */
export interface EdgeConfig {
  /** Dossier de données : autorité locale, certificat serveur, jeton d'administration, configuration. */
  readonly dataDirectory: string;
  readonly database: DatabaseConfig;
  /** Point d'accès HTTPS des agents (toutes les interfaces par défaut). */
  readonly agentEndpoint: { readonly host: string; readonly port: number };
  /** Point d'accès d'administration, limité à la boucle locale. */
  readonly adminEndpoint: { readonly port: number };
  /** Historique des mesures (ADR 0013). */
  readonly history: { readonly retentionDays: number };
}

/** Conservation des mesures brutes : 7 à 30 jours, 30 par défaut (H5). */
export const RETENTION_DAYS = { min: 7, max: 30, default: 30 } as const;

/** Nom du fichier de configuration écrit par le gestionnaire graphique dans le dossier de données. */
export const CONFIG_FILE_NAME = 'edge-config.json';

/** Valeurs par défaut documentées (conception 5.0). */
export const DEFAULT_AGENT_PORT = 8443;
export const DEFAULT_ADMIN_PORT = 8444;

/** Erreur de configuration : message lisible, sans secret. */
export class EdgeConfigError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'EdgeConfigError';
  }
}

/** Dossier de données par défaut selon le système. */
export function defaultDataDirectory(env: NodeJS.ProcessEnv = process.env): string {
  if (process.platform === 'win32') {
    return join(env.ProgramData ?? 'C:\\ProgramData', 'PcSentinel', 'Edge');
  }
  return '/var/lib/pc-sentinel/edge';
}

interface ConfigFile {
  database?: Partial<Omit<DatabaseConfig, 'owner' | 'app'>> & {
    owner?: Partial<DatabaseRole>;
    app?: Partial<DatabaseRole>;
  };
  agentEndpoint?: { host?: string; port?: number };
  adminEndpoint?: { port?: number };
  retentionDays?: number;
}

/**
 * Charge la configuration : fichier `edge-config.json` du dossier de données, puis variables d'environnement
 * `PC_SENTINEL_*` qui le remplacent. Toute valeur manquante ou invalide arrête le démarrage avec un message clair.
 */
export function loadEdgeConfig(env: NodeJS.ProcessEnv = process.env): EdgeConfig {
  const dataDirectory = env.PC_SENTINEL_EDGE_DATA_DIR?.trim() || defaultDataDirectory(env);
  const file = readConfigFile(join(dataDirectory, CONFIG_FILE_NAME));

  const database: DatabaseConfig = {
    host: text(env.PC_SENTINEL_DB_HOST ?? file.database?.host ?? '127.0.0.1', 'hôte PostgreSQL'),
    port: port(env.PC_SENTINEL_DB_PORT ?? file.database?.port ?? 5432, 'port PostgreSQL'),
    name: identifier(env.PC_SENTINEL_DB_NAME ?? file.database?.name, 'nom de la base'),
    schema: identifier(env.PC_SENTINEL_DB_SCHEMA ?? file.database?.schema ?? 'edge', 'schéma'),
    owner: {
      user: identifier(
        env.PC_SENTINEL_DB_OWNER_USER ?? file.database?.owner?.user ?? 'pc_sentinel_owner',
        'rôle propriétaire',
      ),
      password: secret(
        env.PC_SENTINEL_DB_OWNER_PASSWORD ?? file.database?.owner?.password,
        'mot de passe du rôle propriétaire',
      ),
    },
    app: {
      user: identifier(
        env.PC_SENTINEL_DB_APP_USER ?? file.database?.app?.user ?? 'pc_sentinel_app',
        'rôle applicatif',
      ),
      password: secret(
        env.PC_SENTINEL_DB_APP_PASSWORD ?? file.database?.app?.password,
        'mot de passe du rôle applicatif',
      ),
    },
  };

  return {
    dataDirectory,
    database,
    agentEndpoint: {
      host: text(
        env.PC_SENTINEL_EDGE_AGENT_HOST ?? file.agentEndpoint?.host ?? '0.0.0.0',
        'adresse d’écoute',
      ),
      port: port(
        env.PC_SENTINEL_EDGE_AGENT_PORT ?? file.agentEndpoint?.port ?? DEFAULT_AGENT_PORT,
        'port des agents',
      ),
    },
    adminEndpoint: {
      port: port(
        env.PC_SENTINEL_EDGE_ADMIN_PORT ?? file.adminEndpoint?.port ?? DEFAULT_ADMIN_PORT,
        'port d’administration',
      ),
    },
    history: {
      retentionDays: retention(
        env.PC_SENTINEL_EDGE_RETENTION_DAYS ?? file.retentionDays ?? RETENTION_DAYS.default,
      ),
    },
  };
}

function retention(value: unknown): number {
  const parsed = typeof value === 'string' ? Number(value) : value;
  if (
    typeof parsed !== 'number' ||
    !Number.isInteger(parsed) ||
    parsed < RETENTION_DAYS.min ||
    parsed > RETENTION_DAYS.max
  ) {
    throw new EdgeConfigError(
      `Configuration invalide : conservation des mesures (${RETENTION_DAYS.min} à ${RETENTION_DAYS.max} jours).`,
    );
  }
  return parsed;
}

function readConfigFile(path: string): ConfigFile {
  if (!existsSync(path)) {
    return {};
  }
  try {
    const parsed: unknown = JSON.parse(readFileSync(path, 'utf8'));
    if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
      throw new EdgeConfigError(`Le fichier ${path} doit contenir un objet JSON.`);
    }
    return parsed as ConfigFile;
  } catch (error) {
    if (error instanceof EdgeConfigError) {
      throw error;
    }
    throw new EdgeConfigError(`Le fichier ${path} n'est pas un JSON valide.`);
  }
}

function text(value: unknown, label: string): string {
  if (typeof value !== 'string' || value.trim().length === 0 || value.length > 255) {
    throw new EdgeConfigError(`Configuration invalide : ${label}.`);
  }
  return value.trim();
}

function identifier(value: unknown, label: string): string {
  const candidate = text(value, label);
  if (!/^[a-z_][a-z0-9_]{0,62}$/.test(candidate)) {
    throw new EdgeConfigError(
      `Configuration invalide : ${label} (lettres minuscules, chiffres et « _ », 63 caractères au plus).`,
    );
  }
  return candidate;
}

function secret(value: unknown, label: string): string {
  if (typeof value !== 'string' || value.length === 0 || value.length > 1024) {
    throw new EdgeConfigError(`Configuration incomplète : ${label}.`);
  }
  return value;
}

function port(value: unknown, label: string): number {
  const parsed = typeof value === 'string' ? Number(value) : value;
  if (typeof parsed !== 'number' || !Number.isInteger(parsed) || parsed < 0 || parsed > 65535) {
    throw new EdgeConfigError(`Configuration invalide : ${label}.`);
  }
  return parsed;
}
