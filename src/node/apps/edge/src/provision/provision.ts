import { Client } from 'pg';

/** Demande de préparation de la base, transmise par l'entrée standard (jamais en argument ni en variable). */
export interface ProvisionRequest {
  host: string;
  port: number;
  adminUser: string;
  adminPassword: string;
  database: string;
  ownerUser: string;
  ownerPassword: string;
  appUser: string;
  appPassword: string;
}

/** Résultat écrit sur la sortie standard (une ligne JSON), sans aucun mot de passe. */
export type ProvisionResult =
  | {
      ok: true;
      serverVersion: string;
      databaseCreated: boolean;
      rolesCreated: string[];
      rolesUpdated: string[];
    }
  | { ok: false; code: ProvisionErrorCode; message: string };

export type ProvisionErrorCode =
  | 'INVALID_REQUEST'
  | 'UNREACHABLE'
  | 'AUTH_FAILED'
  | 'NOT_AUTHORIZED'
  | 'UNSUPPORTED_VERSION'
  | 'DATABASE_CONFLICT'
  | 'ROLE_LOGIN_FAILED'
  | 'FAILED';

/** Version minimale de PostgreSQL prise en charge. */
export const MINIMUM_SERVER_VERSION = 140000;

const IDENTIFIER = /^[a-z_][a-z0-9_]{0,62}$/;

class ProvisionError extends Error {
  constructor(
    readonly code: ProvisionErrorCode,
    message: string,
  ) {
    super(message);
  }
}

/**
 * Prépare la base du serveur local (ADR 0012, G1) avec un compte administrateur PostgreSQL utilisé une seule fois :
 * rôles propriétaire et applicatif (créés, ou mot de passe remplacé s'ils existent), base créée si absente et
 * réservée à ces rôles, connexions des deux rôles vérifiées. Idempotent : relancer l'assistant est sans risque.
 */
export async function provision(request: ProvisionRequest): Promise<ProvisionResult> {
  try {
    validate(request);
    const admin = client(request, request.adminUser, request.adminPassword, 'postgres');
    await connect(admin, 'administrateur');
    let serverVersion: string;
    let databaseCreated = false;
    const rolesCreated: string[] = [];
    const rolesUpdated: string[] = [];
    try {
      const version = await admin.query<{ server_version: string; server_version_num: string }>(
        "SELECT current_setting('server_version') AS server_version, current_setting('server_version_num') AS server_version_num",
      );
      serverVersion = version.rows[0]?.server_version ?? 'inconnue';
      if (Number(version.rows[0]?.server_version_num ?? 0) < MINIMUM_SERVER_VERSION) {
        throw new ProvisionError(
          'UNSUPPORTED_VERSION',
          `PostgreSQL ${serverVersion} : la version 14 au moins est requise.`,
        );
      }
      const rights = await admin.query<{ allowed: boolean }>(
        'SELECT rolsuper OR (rolcreaterole AND rolcreatedb) AS allowed FROM pg_roles WHERE rolname = current_user',
      );
      if (rights.rows[0]?.allowed !== true) {
        throw new ProvisionError(
          'NOT_AUTHORIZED',
          `Le compte ${request.adminUser} ne peut pas créer de rôles et de bases : utiliser le compte administrateur (postgres).`,
        );
      }

      for (const [user, password] of [
        [request.ownerUser, request.ownerPassword],
        [request.appUser, request.appPassword],
      ] as const) {
        const exists = await admin.query('SELECT 1 FROM pg_roles WHERE rolname = $1', [user]);
        const name = admin.escapeIdentifier(user);
        const secret = admin.escapeLiteral(password);
        if ((exists.rowCount ?? 0) > 0) {
          await admin.query(
            `ALTER ROLE ${name} WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD ${secret}`,
          );
          rolesUpdated.push(user);
        } else {
          await admin.query(
            `CREATE ROLE ${name} WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD ${secret}`,
          );
          rolesCreated.push(user);
        }
      }

      const database = await admin.query<{ owner: string }>(
        'SELECT pg_get_userbyid(datdba) AS owner FROM pg_database WHERE datname = $1',
        [request.database],
      );
      const db = admin.escapeIdentifier(request.database);
      if (database.rows[0] === undefined) {
        await admin.query(
          `CREATE DATABASE ${db} OWNER ${admin.escapeIdentifier(request.ownerUser)} ENCODING 'UTF8' TEMPLATE template0`,
        );
        databaseCreated = true;
      } else if (database.rows[0].owner !== request.ownerUser) {
        throw new ProvisionError(
          'DATABASE_CONFLICT',
          `La base ${request.database} existe déjà et appartient à ${database.rows[0].owner} : choisir un autre nom.`,
        );
      }
      await admin.query(`REVOKE ALL ON DATABASE ${db} FROM PUBLIC`);
      await admin.query(
        `GRANT CONNECT, TEMPORARY ON DATABASE ${db} TO ${admin.escapeIdentifier(request.appUser)}`,
      );
    } finally {
      await admin.end().catch(() => undefined);
    }

    const inDatabase = client(request, request.adminUser, request.adminPassword, request.database);
    await connect(inDatabase, 'administrateur');
    try {
      await inDatabase.query('REVOKE ALL ON SCHEMA public FROM PUBLIC');
    } finally {
      await inDatabase.end().catch(() => undefined);
    }

    for (const [user, password] of [
      [request.ownerUser, request.ownerPassword],
      [request.appUser, request.appPassword],
    ] as const) {
      const check = client(request, user, password, request.database);
      try {
        await check.connect();
        await check.query('SELECT 1');
      } catch (error) {
        throw new ProvisionError(
          'ROLE_LOGIN_FAILED',
          `Connexion du rôle ${user} refusée (${(error as Error).message}) : vérifier pg_hba.conf (méthode scram-sha-256 pour 127.0.0.1).`,
        );
      } finally {
        await check.end().catch(() => undefined);
      }
    }
    return { ok: true, serverVersion, databaseCreated, rolesCreated, rolesUpdated };
  } catch (error) {
    if (error instanceof ProvisionError) {
      return { ok: false, code: error.code, message: error.message };
    }
    return {
      ok: false,
      code: 'FAILED',
      message: `Échec de la préparation : ${(error as Error).message}`,
    };
  }
}

function validate(request: ProvisionRequest): void {
  const texts: [unknown, string][] = [
    [request.host, 'hôte'],
    [request.adminUser, 'compte administrateur'],
    [request.adminPassword, 'mot de passe administrateur'],
  ];
  for (const [value, label] of texts) {
    if (typeof value !== 'string' || value.length === 0 || value.length > 255) {
      throw new ProvisionError('INVALID_REQUEST', `Valeur manquante : ${label}.`);
    }
  }
  if (!Number.isInteger(request.port) || request.port < 1 || request.port > 65535) {
    throw new ProvisionError('INVALID_REQUEST', 'Port PostgreSQL invalide.');
  }
  for (const name of [request.database, request.ownerUser, request.appUser]) {
    if (typeof name !== 'string' || !IDENTIFIER.test(name)) {
      throw new ProvisionError(
        'INVALID_REQUEST',
        `Nom refusé : ${String(name)} (minuscules, chiffres et « _ »).`,
      );
    }
  }
  if (request.ownerUser === request.appUser) {
    throw new ProvisionError(
      'INVALID_REQUEST',
      'Les rôles propriétaire et applicatif doivent être distincts.',
    );
  }
  for (const password of [request.ownerPassword, request.appPassword]) {
    if (typeof password !== 'string' || !/^[\x21-\x7e]{16,128}$/.test(password)) {
      throw new ProvisionError(
        'INVALID_REQUEST',
        'Mot de passe de rôle invalide (16 à 128 caractères imprimables).',
      );
    }
  }
}

function client(
  request: ProvisionRequest,
  user: string,
  password: string,
  database: string,
): Client {
  return new Client({
    host: request.host,
    port: request.port,
    user,
    password,
    database,
    connectionTimeoutMillis: 8_000,
    application_name: 'pc-sentinel-edge-provision',
  });
}

async function connect(target: Client, who: string): Promise<void> {
  try {
    await target.connect();
  } catch (error) {
    const code = (error as { code?: string }).code;
    if (code === '28P01' || code === '28000') {
      throw new ProvisionError(
        'AUTH_FAILED',
        `Identifiants du compte ${who} refusés par PostgreSQL.`,
      );
    }
    if (
      code === 'ECONNREFUSED' ||
      code === 'ENOTFOUND' ||
      code === 'EHOSTUNREACH' ||
      /timeout/i.test((error as Error).message)
    ) {
      throw new ProvisionError(
        'UNREACHABLE',
        'PostgreSQL injoignable : vérifier l’adresse, le port et que le service est démarré.',
      );
    }
    throw error;
  }
}
