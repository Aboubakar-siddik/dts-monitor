import { randomUUID } from 'node:crypto';
import { copyFileSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { ContractValidator } from '../contract/contract-validator';
import { defaultMigrationsDirectory, migrate } from '../database/migrator';
import { type RunningEdgeServer, startEdgeServer } from '../edge-server';
import { TestKey, type TestResponse, adminRequest, agentRequest } from '../test-support/test-agent';
import {
  TEST_SERVER_NAMES,
  TestClock,
  type TestEnvironment,
  createTestEnvironment,
  databaseConfigured,
  ownerQuery,
} from '../test-support/test-environment';
import { runAggregation } from './aggregation';
import { maintainPartitions, utcDay } from './partitions';

const DAY_MS = 86_400_000;
const HOUR_MS = 3_600_000;
const MINUTE_MS = 60_000;
const contract = new ContractValidator();

function dayName(day: Date): string {
  return `observation_p${day.toISOString().slice(0, 10).replaceAll('-', '')}`;
}

async function partitionsOf(environment: TestEnvironment, parent: string): Promise<string[]> {
  const rows = await ownerQuery<{ relname: string }>(
    environment.config,
    `SELECT c.relname FROM pg_inherits i
       JOIN pg_class c ON c.oid = i.inhrelid
       JOIN pg_class p ON p.oid = i.inhparent
       JOIN pg_namespace n ON n.oid = p.relnamespace
      WHERE p.relname = $1 AND n.nspname = $2
      ORDER BY c.relname`,
    [parent, environment.config.database.schema],
  );
  return rows.map((row) => row.relname);
}

describe.skipIf(!databaseConfigured)('historique : migration 0002 et partitions', () => {
  it('convertit observation en table partitionnée sans perdre les mesures de la 0001', async () => {
    const environment = createTestEnvironment();
    const onlyFirst = mkdtempSync(join(tmpdir(), 'dts-edge-0001-'));
    try {
      copyFileSync(
        join(defaultMigrationsDirectory(), '0001_serveur_minimal.sql'),
        join(onlyFirst, '0001_serveur_minimal.sql'),
      );
      expect((await migrate(environment.config.database, onlyFirst)).applied).toEqual([
        '0001_serveur_minimal',
      ]);

      // Données d'une base 0001 : la chaîne installation → bien n'est pas utile ici, sa contrainte est levée.
      const orgId = randomUUID();
      const serieId = randomUUID();
      const today = utcDay(new Date());
      const recent = new Date(today.getTime() - DAY_MS + 10 * HOUR_MS);
      const old = new Date(today.getTime() - 45 * DAY_MS + 8 * HOUR_MS);
      const constraint = await ownerQuery<{ conname: string }>(
        environment.config,
        `SELECT conname FROM pg_constraint
          WHERE conrelid = 'serie'::regclass AND contype = 'f' AND pg_get_constraintdef(oid) LIKE '%installation%'`,
      );
      await ownerQuery(
        environment.config,
        `ALTER TABLE serie DROP CONSTRAINT "${constraint[0]?.conname ?? ''}"`,
      );
      await ownerQuery(
        environment.config,
        "INSERT INTO organisation (id, nom, statut, cree_le) VALUES ($1, 'Org', 'active', now())",
        [orgId],
      );
      await ownerQuery(
        environment.config,
        `INSERT INTO serie (org_id, id, installation_id, indicateur, composant_ref, unite)
         VALUES ($1, $2, $3, 'cpu.usage', 'system', 'percent')`,
        [orgId, serieId, randomUUID()],
      );
      await ownerQuery(
        environment.config,
        `INSERT INTO observation (org_id, serie_id, mesure_le, lot_ref, rang, recu_le, valeur, qualite)
         VALUES ($1, $2, $3, $5, 0, $3, 12.5, 'valid'),
                ($1, $2, $4, $5, 1, $4, NULL, 'unsupported')`,
        [orgId, serieId, recent, old, randomUUID()],
      );

      const report = await migrate(environment.config.database, defaultMigrationsDirectory());
      expect(report.applied).toEqual([
        '0002_historique_mesures',
        '0003_presence_alertes',
        '0004_organisation_parc',
      ]);
      const partitioned = await ownerQuery<{ relname: string }>(
        environment.config,
        `SELECT c.relname FROM pg_partitioned_table t
           JOIN pg_class c ON c.oid = t.partrelid
           JOIN pg_namespace n ON n.oid = c.relnamespace
          WHERE n.nspname = $1 ORDER BY c.relname`,
        [environment.config.database.schema],
      );
      expect(partitioned.map((row) => row.relname)).toEqual(['agregat', 'observation']);
      expect(await partitionsOf(environment, 'observation')).toEqual([
        dayName(utcDay(old)),
        dayName(utcDay(recent)),
      ]);
      const kept = await ownerQuery<{ valeur: number | null; qualite: string }>(
        environment.config,
        'SELECT valeur, qualite FROM observation ORDER BY mesure_le',
      );
      expect(kept).toEqual([
        { valeur: null, qualite: 'unsupported' },
        { valeur: 12.5, qualite: 'valid' },
      ]);
      const leftover = await ownerQuery(
        environment.config,
        "SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = $1 AND c.relname = 'observation_avant_0002'",
        [environment.config.database.schema],
      );
      expect(leftover).toHaveLength(0);

      // Maintenance : jours de la conservation (30 j) jusqu'à J+2 créés, la partition de 45 jours supprimée.
      const now = new Date();
      const first = await maintainPartitions(environment.config.database, now, 30);
      expect(first.dropped).toEqual([dayName(utcDay(old))]);
      const days = await partitionsOf(environment, 'observation');
      expect(days).toHaveLength(30 + 1 + 1 + 2);
      expect(days[0]).toBe(dayName(new Date(today.getTime() - 31 * DAY_MS)));
      expect(days[days.length - 1]).toBe(dayName(new Date(today.getTime() + 2 * DAY_MS)));
      expect(await partitionsOf(environment, 'agregat')).toHaveLength(12 + 1 + 1);
      const second = await maintainPartitions(environment.config.database, now, 30);
      expect(second).toEqual({ created: [], dropped: [] });
      expect(
        await ownerQuery(environment.config, 'SELECT 1 FROM observation WHERE serie_id = $1', [
          serieId,
        ]),
      ).toHaveLength(1);

      // Conservation réduite à 7 jours : les partitions plus anciennes disparaissent.
      const reduced = await maintainPartitions(environment.config.database, now, 7);
      expect(reduced.created).toEqual([]);
      expect(reduced.dropped).toHaveLength(31 - 8);
      expect(await partitionsOf(environment, 'observation')).toHaveLength(7 + 1 + 1 + 2);
    } finally {
      rmSync(onlyFirst, { recursive: true, force: true });
      await environment.dispose();
    }
  }, 60_000);
});

describe.skipIf(!databaseConfigured)('historique : réception, agrégats et séries', () => {
  let environment: TestEnvironment;
  let server: RunningEdgeServer;
  const clock = new TestClock();
  let ca: string;
  let token: string;
  let identity: { cert: string; key: string };
  let installationId: string;
  let assetId: string;
  /** Heure UTC complète, trois heures avant le début du test. */
  const hour = new Date(Math.floor((clock.now().getTime() - 3 * HOUR_MS) / HOUR_MS) * HOUR_MS);
  let sequence = 0;

  const admin = (path: string) => adminRequest(server.runtime.ports.admin, 'GET', path, token);

  function observation(at: Date, value?: number) {
    return {
      metric: 'cpu.usage',
      component: 'system',
      measuredAt: at.toISOString(),
      unit: 'percent',
      quality: value === undefined ? 'unsupported' : 'valid',
      ...(value === undefined ? {} : { value }),
    };
  }

  async function send(observations: unknown[]): Promise<void> {
    sequence += 1;
    const response = await agentRequest(
      server.runtime.ports.agent,
      'POST',
      '/edge/v1/agent/batches',
      {
        ca,
        identity,
        body: {
          batches: [
            {
              id: randomUUID(),
              sequence: String(sequence),
              schemaVersion: 1,
              payload: { kind: 'measurements', observations },
            },
          ],
        },
      },
    );
    expect(response.status, JSON.stringify(response.body)).toBe(200);
    expect((response.body as { results: { status: string }[] }).results[0]?.status).toBe(
      'accepted',
    );
  }

  function series(start: Date, end: Date, extra = ''): Promise<TestResponse> {
    return admin(
      `/admin/v1/assets/${assetId}/series?metric=cpu.usage&start=${start.toISOString()}&end=${end.toISOString()}${extra}`,
    );
  }

  function expectPage(response: TestResponse): {
    items: {
      start: string;
      seconds: number;
      validCount: number;
      expectedCount: number;
      average?: number;
      component: string;
    }[];
    nextCursor?: string;
  } {
    expect(response.status, JSON.stringify(response.body)).toBe(200);
    expect(contract.validate('SeriesPointPage', response.body)).toEqual({ valid: true });
    return response.body as ReturnType<typeof expectPage>;
  }

  beforeAll(async () => {
    environment = createTestEnvironment();
    server = await startEdgeServer(environment.config, {
      clock,
      serverNames: TEST_SERVER_NAMES,
      logger: false,
      aggregationIntervalMs: 0,
    });
    ca = server.runtime.pki.authorityPem;
    token = server.runtime.adminToken;
    const invitation = await adminRequest(
      server.runtime.ports.admin,
      'POST',
      '/admin/v1/invitations',
      token,
      {},
    );
    const key = await TestKey.create();
    const requestId = randomUUID();
    const enrollment = await agentRequest(
      server.runtime.ports.agent,
      'POST',
      '/edge/v1/enrollments',
      {
        ca,
        body: {
          requestId,
          invitationCode: (invitation.body as { oneTimeCode: string }).oneTimeCode,
          certificateRequest: await key.certificateRequest(requestId),
        },
      },
    );
    expect(enrollment.status).toBe(201);
    const body = enrollment.body as {
      installationId: string;
      assetId: string;
      certificate: string;
    };
    installationId = body.installationId;
    assetId = body.assetId;
    identity = { cert: body.certificate, key: key.privateKeyPem };
  }, 120_000);

  afterAll(async () => {
    await server?.close();
    await environment?.dispose();
  }, 60_000);

  it('crée les partitions au démarrage', async () => {
    const days = await partitionsOf(environment, 'observation');
    expect(days).toContain(dayName(utcDay(clock.now())));
    expect(days).toHaveLength(30 + 1 + 1 + 2);
  });

  it('ignore à la réception les mesures hors conservation ou trop en avance, garde le rang d’origine', async () => {
    await send([
      observation(new Date(clock.now().getTime() - 40 * DAY_MS), 99),
      observation(hour, 10),
      observation(new Date(hour.getTime() + MINUTE_MS), 20),
      observation(new Date(clock.now().getTime() + 2 * DAY_MS), 99),
      observation(new Date(hour.getTime() + 2 * MINUTE_MS), 30),
      observation(new Date(hour.getTime() + 3 * MINUTE_MS)),
    ]);
    const stored = await ownerQuery<{ rang: string; valeur: number | null }>(
      environment.config,
      `SELECT o.rang, o.valeur FROM observation o JOIN serie s ON s.id = o.serie_id
        WHERE s.installation_id = $1 ORDER BY o.rang`,
      [installationId],
    );
    expect(stored).toEqual([
      { rang: '1', valeur: 10 },
      { rang: '2', valeur: 20 },
      { rang: '4', valeur: 30 },
      { rang: '5', valeur: null },
    ]);
  });

  it('calcule les agrégats horaires et journaliers ; une lacune reste un écart valides/attendus', async () => {
    // Marge de 2 minutes : une réception trop récente attend le passage suivant.
    expect(await runAggregation(server.runtime)).toEqual({ hours: 0, days: 0 });
    clock.advance(3 * MINUTE_MS);
    const report = await runAggregation(server.runtime);
    expect(report).toEqual({ hours: 1, days: 1 });
    const hourly = await ownerQuery<Record<string, unknown>>(
      environment.config,
      `SELECT minimum, maximum, somme, valides, attendus, revision FROM agregat
        WHERE duree_s = 3600 AND debut = $1`,
      [hour],
    );
    expect(hourly).toEqual([
      { minimum: 10, maximum: 30, somme: 60, valides: '3', attendus: '60', revision: '1' },
    ]);
    const daily = await ownerQuery<{ valides: string; somme: number }>(
      environment.config,
      'SELECT valides, somme FROM agregat WHERE duree_s = 86400',
    );
    expect(daily).toEqual([{ valides: '3', somme: 60 }]);
    expect(await runAggregation(server.runtime)).toEqual({ hours: 0, days: 0 });
  });

  it('recalcule l’intervalle quand un lot arrive en retard (révision incrémentée)', async () => {
    await send([observation(new Date(hour.getTime() + 10 * MINUTE_MS), 40)]);
    clock.advance(3 * MINUTE_MS);
    expect(await runAggregation(server.runtime)).toEqual({ hours: 1, days: 1 });
    const rows = await ownerQuery<Record<string, unknown>>(
      environment.config,
      'SELECT duree_s, maximum, valides, revision FROM agregat ORDER BY duree_s',
    );
    expect(rows).toEqual([
      { duree_s: '3600', maximum: 40, valides: '4', revision: '2' },
      { duree_s: '86400', maximum: 40, valides: '4', revision: '2' },
    ]);
  });

  it('séries brutes (≤ 24 h) : points par mesure, lacune sans moyenne, pagination par curseur', async () => {
    const end = new Date(hour.getTime() + HOUR_MS);
    const all = expectPage(await series(hour, end));
    expect(all.nextCursor).toBeUndefined();
    expect(all.items.map((item) => [item.validCount, item.expectedCount, item.average])).toEqual([
      [1, 1, 10],
      [1, 1, 20],
      [1, 1, 30],
      [0, 1, undefined],
      [1, 1, 40],
    ]);
    expect(all.items.every((item) => item.seconds === 60 && item.component === 'system')).toBe(
      true,
    );

    const collected: string[] = [];
    let cursor: string | undefined;
    let pages = 0;
    do {
      const page = expectPage(
        await series(hour, end, `&limit=2${cursor ? `&cursor=${cursor}` : ''}`),
      );
      collected.push(...page.items.map((item) => item.start));
      cursor = page.nextCursor;
      pages += 1;
    } while (cursor !== undefined && pages < 10);
    expect(pages).toBe(3);
    expect(collected).toEqual(all.items.map((item) => item.start));
  });

  it('séries horaires (≤ 8 jours) puis journalières au-delà', async () => {
    const end = new Date(hour.getTime() + HOUR_MS);
    const hourly = expectPage(await series(new Date(hour.getTime() - 2 * DAY_MS), end));
    expect(hourly.items).toEqual([
      {
        start: hour.toISOString(),
        seconds: 3600,
        validCount: 4,
        expectedCount: 60,
        average: 25,
        unit: 'percent',
        component: 'system',
      },
    ]);
    const daily = expectPage(await series(new Date(hour.getTime() - 30 * DAY_MS), end));
    expect(daily.items).toHaveLength(1);
    expect(daily.items[0]).toMatchObject({ seconds: 86400, validCount: 4, average: 25 });
  });

  it('refuse une demande invalide ou un bien inconnu', async () => {
    const end = new Date(hour.getTime() + HOUR_MS);
    expect(
      (
        await admin(
          `/admin/v1/assets/${assetId}/series?metric=disk.temp&start=${hour.toISOString()}&end=${end.toISOString()}`,
        )
      ).status,
    ).toBe(400);
    expect((await series(end, hour)).status).toBe(400);
    expect((await series(hour, end, '&limit=0')).status).toBe(400);
    expect((await series(hour, end, '&cursor=@@@')).status).toBe(400);
    expect(
      (
        await admin(
          `/admin/v1/assets/${randomUUID()}/series?metric=cpu.usage&start=${hour.toISOString()}&end=${end.toISOString()}`,
        )
      ).body,
    ).toMatchObject({ code: 'ASSET_UNKNOWN' });
    const unauthenticated = await adminRequest(
      server.runtime.ports.admin,
      'GET',
      `/admin/v1/assets/${assetId}/series?metric=cpu.usage&start=${hour.toISOString()}&end=${end.toISOString()}`,
      'jeton-faux',
    );
    expect(unauthenticated.status).toBe(401);
  });
});
