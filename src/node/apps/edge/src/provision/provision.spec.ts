import { randomBytes } from 'node:crypto';
import { Client } from 'pg';
import { afterAll, describe, expect, it } from 'vitest';
import '../test-support/test-environment';
import { type ProvisionRequest, provision } from './provision';

const adminPassword = process.env.PC_SENTINEL_DOCKER_ADMIN_PASSWORD;
const port = Number(process.env.PC_SENTINEL_DB_DOCKER_PORT ?? 15432);
const suffix = randomBytes(4).toString('hex');

function request(overrides: Partial<ProvisionRequest> = {}): ProvisionRequest {
  return {
    host: '127.0.0.1',
    port,
    adminUser: 'pc_sentinel_admin',
    adminPassword: adminPassword ?? '',
    database: `pcs_prov_${suffix}`,
    ownerUser: `pcs_prov_owner_${suffix}`,
    ownerPassword: randomBytes(24).toString('base64url'),
    appUser: `pcs_prov_app_${suffix}`,
    appPassword: randomBytes(24).toString('base64url'),
    ...overrides,
  };
}

/** Tests sur le PostgreSQL Docker de développement (compte administrateur disponible dans .env). */
describe.skipIf(adminPassword === undefined)(
  'préparation de la base (PostgreSQL Docker de développement)',
  () => {
    afterAll(async () => {
      const admin = new Client({
        host: '127.0.0.1',
        port,
        user: 'pc_sentinel_admin',
        password: adminPassword,
        database: 'postgres',
      });
      await admin.connect();
      await admin.query(`DROP DATABASE IF EXISTS pcs_prov_${suffix}`);
      await admin.query(`DROP DATABASE IF EXISTS pcs_prov_other_${suffix}`);
      await admin.query(`DROP ROLE IF EXISTS pcs_prov_owner_${suffix}`);
      await admin.query(`DROP ROLE IF EXISTS pcs_prov_app_${suffix}`);
      await admin.end();
    });

    it('crée les rôles et la base, vérifie leurs connexions, puis reste idempotente', async () => {
      const first = request();
      expect(await provision(first)).toMatchObject({
        ok: true,
        databaseCreated: true,
        rolesCreated: [first.ownerUser, first.appUser],
      });

      const again = request();
      expect(await provision(again)).toMatchObject({
        ok: true,
        databaseCreated: false,
        rolesUpdated: [again.ownerUser, again.appUser],
      });

      const app = new Client({
        host: '127.0.0.1',
        port,
        user: again.appUser,
        password: again.appPassword,
        database: again.database,
      });
      await app.connect();
      await expect(app.query('CREATE TABLE public.intrusion (id int)')).rejects.toMatchObject({
        code: '42501',
      });
      await app.end();
    }, 60_000);

    it('signale des identifiants refusés, un serveur injoignable, une demande invalide et un conflit de base', async () => {
      expect(await provision(request({ adminPassword: 'mauvais-mot-de-passe' }))).toMatchObject({
        ok: false,
        code: 'AUTH_FAILED',
      });
      expect(await provision(request({ port: 1 }))).toMatchObject({
        ok: false,
        code: 'UNREACHABLE',
      });
      expect(await provision(request({ database: 'Base-Invalide' }))).toMatchObject({
        ok: false,
        code: 'INVALID_REQUEST',
      });
      expect(await provision(request({ ownerPassword: 'court' }))).toMatchObject({
        ok: false,
        code: 'INVALID_REQUEST',
      });
      expect(await provision(request({ database: 'postgres' }))).toMatchObject({
        ok: false,
        code: 'DATABASE_CONFLICT',
      });
    }, 60_000);
  },
);
