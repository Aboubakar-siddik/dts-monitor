import { randomUUID } from 'node:crypto';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { type ContractSchemaName, ContractValidator } from '../contract/contract-validator';
import { type RunningEdgeServer, startEdgeServer } from '../edge-server';
import {
  type ClientIdentity,
  TestKey,
  type TestResponse,
  adminRequest,
  agentRequest,
} from '../test-support/test-agent';
import {
  TEST_SERVER_NAMES,
  TestClock,
  type TestEnvironment,
  createTestEnvironment,
  databaseConfigured,
  ownerQuery,
} from '../test-support/test-environment';
import { AUTO_CLOSE_MS, runEvaluation } from './evaluation';

const MINUTE = 60_000;
const contract = new ContractValidator();

interface Agent {
  installationId: string;
  assetId: string;
  identity: ClientIdentity;
  sequence: number;
}

interface IncidentItem {
  id: string;
  assetId: string;
  state: string;
  severity: string;
  ruleCode: string;
  ruleVersion: number;
  component: string;
  revision: number;
  category: string;
  resolvedAt?: string;
  closedAt?: string;
}

function expectContract(response: TestResponse, status: number, schema: ContractSchemaName): void {
  expect(response.status, JSON.stringify(response.body)).toBe(status);
  expect(contract.validate(schema, response.body), JSON.stringify(response.body)).toEqual({
    valid: true,
  });
}

describe.skipIf(!databaseConfigured)('présence, règles et incidents (PostgreSQL réel)', () => {
  let environment: TestEnvironment;
  let server: RunningEdgeServer;
  const clock = new TestClock();
  let ca: string;
  let token: string;
  let a: Agent;
  let b: Agent;
  let c: Agent;
  const alive = new Set<Agent>();

  const admin = (method: string, path: string, body?: unknown, headers?: Record<string, string>) =>
    adminRequest(server.runtime.ports.admin, method, path, token, body, headers);

  async function enroll(): Promise<Agent> {
    const invitation = await admin('POST', '/admin/v1/invitations', {});
    const key = await TestKey.create();
    const requestId = randomUUID();
    const response = await agentRequest(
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
    expect(response.status).toBe(201);
    const body = response.body as { installationId: string; assetId: string; certificate: string };
    return {
      installationId: body.installationId,
      assetId: body.assetId,
      identity: { cert: body.certificate, key: key.privateKeyPem },
      sequence: 0,
    };
  }

  async function contact(agent: Agent, powerEvent?: 'suspend' | 'shutdown'): Promise<void> {
    const response = await agentRequest(
      server.runtime.ports.agent,
      'POST',
      '/edge/v1/agent/contact',
      {
        ca,
        identity: agent.identity,
        body: {
          sentAt: clock.now().toISOString(),
          agentVersion: '0.4.13',
          policyRevision: 1,
          queueDepth: 0,
          ...(powerEvent === undefined ? {} : { powerEvent }),
        },
      },
    );
    expect(response.status, JSON.stringify(response.body)).toBe(200);
  }

  async function batch(agent: Agent, payload: unknown): Promise<void> {
    agent.sequence += 1;
    const response = await agentRequest(
      server.runtime.ports.agent,
      'POST',
      '/edge/v1/agent/batches',
      {
        ca,
        identity: agent.identity,
        body: {
          batches: [
            { id: randomUUID(), sequence: String(agent.sequence), schemaVersion: 1, payload },
          ],
        },
      },
    );
    expect(response.status, JSON.stringify(response.body)).toBe(200);
    expect((response.body as { results: { status: string }[] }).results[0]?.status).toBe(
      'accepted',
    );
  }

  /** Mesures d'un indicateur, une par minute, la dernière à l'heure courante. */
  async function samples(
    agent: Agent,
    metric: string,
    component: string,
    unit: string,
    values: number[],
    spacingMs = MINUTE,
    endOffsetMs = 0,
  ): Promise<void> {
    const end = clock.now().getTime() - endOffsetMs;
    await batch(agent, {
      kind: 'measurements',
      observations: values.map((value, index) => ({
        metric,
        component,
        measuredAt: new Date(end - (values.length - 1 - index) * spacingMs).toISOString(),
        unit,
        quality: 'valid',
        value,
      })),
    });
  }

  async function inventory(agent: Agent, items: unknown[]): Promise<void> {
    clock.advance(MINUTE);
    await batch(agent, {
      kind: 'inventory',
      snapshot: {
        observedAt: clock.now().toISOString(),
        coverage: 'complete',
        hostName: 'PC-TEST',
        items,
      },
    });
  }

  async function evaluate() {
    for (const agent of alive) {
      await contact(agent);
    }
    return runEvaluation(server.runtime);
  }

  async function incidents(agent: Agent, code?: string): Promise<IncidentItem[]> {
    const response = await admin('GET', `/admin/v1/incidents?assetId=${agent.assetId}`);
    expectContract(response, 200, 'IncidentPage');
    const items = (response.body as { items: IncidentItem[] }).items;
    return code === undefined ? items : items.filter((item) => item.ruleCode === code);
  }

  async function installation(agent: Agent) {
    const response = await admin('GET', '/admin/v1/installations');
    return (
      response.body as {
        installationId: string;
        state: string;
        announcedAt: string | null;
        health: string;
        activeIncidents: number;
      }[]
    ).find((item) => item.installationId === agent.installationId);
  }

  beforeAll(async () => {
    environment = createTestEnvironment();
    server = await startEdgeServer(environment.config, {
      clock,
      serverNames: TEST_SERVER_NAMES,
      logger: false,
      aggregationIntervalMs: 0,
      evaluationIntervalMs: 0,
    });
    ca = server.runtime.pki.authorityPem;
    token = server.runtime.adminToken;
    a = await enroll();
    b = await enroll();
    c = await enroll();
  }, 120_000);

  afterAll(async () => {
    await server?.close();
    await environment?.dispose();
  }, 60_000);

  it('insère le catalogue de règles par défaut, une seule fois', async () => {
    const response = await admin('GET', '/admin/v1/rules');
    expectContract(response, 200, 'RuleList');
    const items = (response.body as { items: { code: string; version: number }[] }).items;
    expect(items.map((item) => item.code)).toEqual([
      'cpu.high',
      'memory.high',
      'disk.low',
      'disk.full',
      'temperature.high',
      'smart.degraded',
      'contact.lost',
    ]);
    expect(items.every((item) => item.version === 1)).toBe(true);
    expect(items[0]).toMatchObject({
      kind: 'measurement',
      metric: 'cpu.usage',
      unit: 'percent',
      direction: 'above',
      openThreshold: 90,
      recoveryThreshold: 80,
      holdSeconds: 300,
      minimumCoverage: 0.6,
      severity: 'warning',
      enabled: true,
    });
  });

  it('modifie une règle en nouvelle version, refuse les versions périmées et les seuils incohérents', async () => {
    const updated = await admin('PUT', '/admin/v1/rules/contact.lost', {
      expectedVersion: 1,
      enabled: true,
      severity: 'warning',
      holdSeconds: 300,
    });
    expectContract(updated, 200, 'Rule');
    expect(updated.body).toMatchObject({ code: 'contact.lost', version: 2, holdSeconds: 300 });

    const stale = await admin('PUT', '/admin/v1/rules/contact.lost', {
      expectedVersion: 1,
      enabled: true,
      severity: 'warning',
      holdSeconds: 600,
    });
    expect(stale.status).toBe(409);
    expect((stale.body as { code: string }).code).toBe('RULE_VERSION_CONFLICT');

    const thresholds = await admin('PUT', '/admin/v1/rules/contact.lost', {
      expectedVersion: 2,
      enabled: true,
      severity: 'warning',
      holdSeconds: 300,
      openThreshold: 10,
    });
    expect(thresholds.status).toBe(400);

    const hysteresis = await admin('PUT', '/admin/v1/rules/cpu.high', {
      expectedVersion: 1,
      enabled: true,
      severity: 'warning',
      holdSeconds: 300,
      openThreshold: 80,
      recoveryThreshold: 85,
    });
    expect(hysteresis.status).toBe(400);
    expect(
      (
        await admin('PUT', '/admin/v1/rules/inconnue', {
          expectedVersion: 1,
          enabled: true,
          severity: 'warning',
          holdSeconds: 300,
        })
      ).status,
    ).toBe(404);

    const unchanged = await admin('PUT', '/admin/v1/rules/contact.lost', {
      expectedVersion: 2,
      enabled: true,
      severity: 'warning',
      holdSeconds: 300,
    });
    expect((unchanged.body as { version: number }).version).toBe(2);
    const versions = await ownerQuery<{ count: string }>(
      environment.config,
      "SELECT count(*) AS count FROM regle WHERE code = 'contact.lost'",
    );
    expect(versions[0]?.count).toBe('2');
  });

  it('ne constate aucune perte de contact pendant la réobservation qui suit le démarrage', async () => {
    clock.advance(7 * MINUTE);
    await runEvaluation(server.runtime);
    expect(await incidents(a)).toEqual([]);
    expect(await incidents(b)).toEqual([]);
    alive.add(a).add(b).add(c);
    await evaluate();
  });

  it('présence : en ligne, en retard après 3 cadences, hors ligne après 6, veille annoncée puis réveil', async () => {
    await contact(a);
    expect((await installation(a))?.state).toBe('online');
    clock.advance(91_000);
    expect((await installation(a))?.state).toBe('delayed');
    clock.advance(90_000);
    expect((await installation(a))?.state).toBe('offline');

    await contact(a, 'suspend');
    clock.advance(20 * MINUTE);
    const suspended = await installation(a);
    expect(suspended?.state).toBe('suspended');
    expect(suspended?.announcedAt).not.toBeNull();

    await contact(a, 'shutdown');
    expect((await installation(a))?.state).toBe('shutdown');
    await contact(a);
    expect(await installation(a)).toMatchObject({ state: 'online', announcedAt: null });
  });

  it('processeur : ouverture après la durée, pas de cascade, oscillation sans effet, rétablissement, réouverture', async () => {
    await samples(a, 'cpu.usage', 'system', 'percent', [95, 96, 97, 98, 99]);
    await evaluate();
    let found = await incidents(a, 'cpu.high');
    expect(found).toHaveLength(1);
    expect(found[0]).toMatchObject({
      state: 'open',
      severity: 'warning',
      category: 'cpu',
      component: 'system',
      ruleVersion: 1,
      revision: 1,
    });
    expect(await installation(a)).toMatchObject({ health: 'warning', activeIncidents: 1 });
    const id = found[0]?.id;

    await evaluate();
    expect(await incidents(a, 'cpu.high')).toHaveLength(1);

    clock.advance(5 * MINUTE);
    await samples(a, 'cpu.usage', 'system', 'percent', [85, 86, 85, 84, 85]);
    await evaluate();
    expect((await incidents(a, 'cpu.high'))[0]).toMatchObject({ id, state: 'open', revision: 1 });

    clock.advance(5 * MINUTE);
    await samples(a, 'cpu.usage', 'system', 'percent', [50, 40, 45, 30, 20]);
    await evaluate();
    found = await incidents(a, 'cpu.high');
    expect(found[0]).toMatchObject({ id, state: 'resolved', revision: 2 });
    expect(found[0]?.resolvedAt).toBeDefined();
    expect((await installation(a))?.health).toBe('normal');

    clock.advance(5 * MINUTE);
    await samples(a, 'cpu.usage', 'system', 'percent', [95, 95, 95, 95, 95]);
    await evaluate();
    found = await incidents(a, 'cpu.high');
    expect(found).toHaveLength(1);
    expect(found[0]).toMatchObject({ id, state: 'open', revision: 3 });

    clock.advance(11 * MINUTE);
    await evaluate();
    expect((await incidents(a, 'cpu.high'))[0]).toMatchObject({ id, state: 'open', revision: 3 });
  });

  it('couverture insuffisante ou mesures anciennes : aucun incident', async () => {
    await samples(b, 'cpu.usage', 'system', 'percent', [99, 99], MINUTE, 0);
    await samples(b, 'cpu.usage', 'system', 'percent', [99, 99, 99, 99, 99], MINUTE, 2 * 3_600_000);
    await evaluate();
    expect(await incidents(b, 'cpu.high')).toEqual([]);
  });

  it('mémoire et espace libre évalués en pourcentage ; santé critique du poste', async () => {
    await inventory(c, [
      { kind: 'volume', label: 'C:', capacityBytes: '100000000000' },
      { kind: 'disk', label: 'NVMe SSD', serial: 'S1', health: 'normal' },
    ]);
    await samples(c, 'memory.used', 'system', 'bytes', [9.5e9, 9.6e9, 9.5e9, 9.7e9, 9.5e9]);
    await samples(c, 'memory.available', 'system', 'bytes', [0.5e9, 0.4e9, 0.5e9, 0.3e9, 0.5e9]);
    await samples(c, 'volume.free', 'C:', 'bytes', [4e9, 4e9, 4e9], 5 * MINUTE);
    await evaluate();
    expect((await incidents(c, 'memory.high'))[0]).toMatchObject({
      state: 'open',
      category: 'memory',
    });
    expect((await incidents(c, 'disk.low'))[0]).toMatchObject({
      component: 'C:',
      severity: 'warning',
    });
    expect((await incidents(c, 'disk.full'))[0]).toMatchObject({
      component: 'C:',
      severity: 'critical',
    });
    expect(await installation(c)).toMatchObject({ health: 'critical', activeIncidents: 3 });
  });

  it('SMART : dégradé ouvre, critique aggrave, normal rétablit', async () => {
    await inventory(c, [{ kind: 'disk', label: 'NVMe SSD', serial: 'S1', health: 'degraded' }]);
    await evaluate();
    expect((await incidents(c, 'smart.degraded'))[0]).toMatchObject({
      component: 'S1',
      state: 'open',
      severity: 'warning',
    });
    await inventory(c, [{ kind: 'disk', label: 'NVMe SSD', serial: 'S1', health: 'critical' }]);
    await evaluate();
    expect((await incidents(c, 'smart.degraded'))[0]?.severity).toBe('critical');
    await inventory(c, [{ kind: 'disk', label: 'NVMe SSD', serial: 'S1', health: 'normal' }]);
    await evaluate();
    expect((await incidents(c, 'smart.degraded'))[0]?.state).toBe('resolved');
  });

  it('décisions humaines : If-Match obligatoire et vérifié, prise en charge, clôture, réouverture', async () => {
    const id = (await incidents(a, 'cpu.high'))[0]?.id ?? '';
    const detail = await admin('GET', `/admin/v1/incidents/${id}`);
    expectContract(detail, 200, 'IncidentDetail');
    expect(detail.headers.etag).toBe('"3"');
    const transitions = (detail.body as { transitions: { state: string; actor: string }[] })
      .transitions;
    expect(transitions.map((item) => [item.state, item.actor])).toEqual([
      ['open', 'server'],
      ['resolved', 'server'],
      ['open', 'server'],
    ]);

    const path = `/admin/v1/incidents/${id}/transitions`;
    expect((await admin('POST', path, { action: 'acknowledge' })).status).toBe(428);
    const stale = await admin('POST', path, { action: 'acknowledge' }, { 'If-Match': '"1"' });
    expect(stale.status).toBe(412);
    const acknowledged = await admin(
      'POST',
      path,
      { action: 'acknowledge', comment: 'Pris en charge par l’équipe' },
      { 'If-Match': '"3"' },
    );
    expectContract(acknowledged, 200, 'Incident');
    expect(acknowledged.headers.etag).toBe('"4"');
    expect(acknowledged.body).toMatchObject({ state: 'acknowledged', revision: 4 });
    expect((acknowledged.body as { acknowledgedAt?: string }).acknowledgedAt).toBeDefined();

    const again = await admin('POST', path, { action: 'acknowledge' }, { 'If-Match': '"4"' });
    expect(again.status).toBe(409);
    expect(
      (
        await admin(
          'POST',
          path,
          { action: 'assign', assigneeId: randomUUID() },
          { 'If-Match': '"4"' },
        )
      ).status,
    ).toBe(422);
    expect((await admin('POST', path, { action: 'unknown' }, { 'If-Match': '"4"' })).status).toBe(
      400,
    );

    const closed = await admin('POST', path, { action: 'close' }, { 'If-Match': '"4"' });
    expectContract(closed, 200, 'Incident');
    expect((closed.body as { closedAt?: string }).closedAt).toBeDefined();
    const reopened = await admin('POST', path, { action: 'reopen' }, { 'If-Match': '"5"' });
    expect(reopened.body).toMatchObject({ state: 'open', revision: 6 });
    expect((reopened.body as { closedAt?: string }).closedAt).toBeUndefined();
    expect((await admin('GET', `/admin/v1/incidents/${randomUUID()}`)).status).toBe(404);

    const audits = await ownerQuery<{ count: string }>(
      environment.config,
      "SELECT count(*) AS count FROM audit_instance WHERE action LIKE 'incident %'",
    );
    expect(Number(audits[0]?.count)).toBe(3);
  });

  it('perte de contact : ouverte pour un poste silencieux, jamais pour une veille annoncée ; rétablie au retour', async () => {
    await contact(a, 'suspend');
    alive.delete(a);
    alive.delete(b);
    clock.advance(16 * MINUTE);
    await evaluate();
    expect(await incidents(a, 'contact.lost')).toEqual([]);
    expect((await incidents(b, 'contact.lost'))[0]).toMatchObject({
      component: 'agent',
      state: 'open',
      ruleVersion: 2,
    });
    expect((await installation(b))?.state).toBe('offline');
    expect((await installation(a))?.state).toBe('suspended');

    alive.add(a).add(b);
    await evaluate();
    expect((await incidents(b, 'contact.lost'))[0]?.state).toBe('resolved');
  });

  it('une règle désactivée n’est plus évaluée', async () => {
    const disabled = await admin('PUT', '/admin/v1/rules/cpu.high', {
      expectedVersion: 1,
      enabled: false,
      severity: 'warning',
      holdSeconds: 300,
    });
    expect(disabled.body).toMatchObject({ version: 2, enabled: false });
    await samples(b, 'cpu.usage', 'system', 'percent', [99, 99, 99, 99, 99]);
    await evaluate();
    expect(await incidents(b, 'cpu.high')).toEqual([]);
  });

  it('pagination des incidents et filtre des incidents actifs', async () => {
    const first = await admin('GET', '/admin/v1/incidents?limit=2');
    expectContract(first, 200, 'IncidentPage');
    const page = first.body as { items: IncidentItem[]; nextCursor?: string };
    expect(page.items).toHaveLength(2);
    const rest = await admin(
      'GET',
      `/admin/v1/incidents?limit=200&cursor=${page.nextCursor ?? ''}`,
    );
    const all = await admin('GET', '/admin/v1/incidents');
    expect(
      [...page.items, ...(rest.body as { items: IncidentItem[] }).items].map((item) => item.id),
    ).toEqual((all.body as { items: IncidentItem[] }).items.map((item) => item.id));
    const active = (await admin('GET', '/admin/v1/incidents?active=true')).body as {
      items: IncidentItem[];
    };
    expect(active.items.every((item) => item.closedAt === undefined)).toBe(true);
    expect((await admin('GET', '/admin/v1/incidents?state=bad')).status).toBe(400);
  });

  it('clôture automatiquement un incident rétabli après 24 heures', async () => {
    clock.advance(AUTO_CLOSE_MS + MINUTE);
    await runEvaluation(server.runtime);
    const smart = await incidents(c, 'smart.degraded');
    expect(smart[0]).toMatchObject({ state: 'closed' });
    const last = await ownerQuery<{ acteur: string; commentaire: string }>(
      environment.config,
      `SELECT t.acteur, t.commentaire FROM transition t JOIN incident i ON i.id = t.incident_id
        WHERE i.id = $1 ORDER BY t.revision DESC LIMIT 1`,
      [smart[0]?.id],
    );
    expect(last[0]?.acteur).toBe('server');
    expect(last[0]?.commentaire).toMatch(/24 h/);
  });
});
