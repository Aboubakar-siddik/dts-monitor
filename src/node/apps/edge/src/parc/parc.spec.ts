import { randomBytes, randomUUID } from 'node:crypto';
import { copyFileSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { runEvaluation } from '../alerts/evaluation';
import { type ContractSchemaName, ContractValidator } from '../contract/contract-validator';
import { defaultMigrationsDirectory, migrate } from '../database/migrator';
import { type RunningEdgeServer, startEdgeServer } from '../edge-server';
import {
  type ClientIdentity,
  TestKey,
  type TestResponse,
  adminRequest,
  agentRequest,
  foreignIdentity,
} from '../test-support/test-agent';
import {
  TEST_SERVER_NAMES,
  TestClock,
  type TestEnvironment,
  createTestEnvironment,
  databaseConfigured,
  ownerQuery,
} from '../test-support/test-environment';
import { generateLabelReference, normalizeLabelReference } from './labels.service';
import { normalizeAddress } from './refusals';
import { fold, normalizeTags } from './assets.service';

const MINUTE = 60_000;
const contract = new ContractValidator();

interface Agent {
  installationId: string;
  assetId: string;
  assetNumber: string;
  organizationId: string;
  identity: ClientIdentity;
  sequence: number;
}

interface AssetItem {
  id: string;
  assetNumber: string;
  name: string;
  groupId?: string;
  siteId?: string;
  revision: number;
  agent: string;
  lifecycle: string;
  tags: string[];
  hostname?: string;
  serial?: string;
  responsible?: string;
  labelReference?: string;
  maintenance: boolean;
  maintenanceUntil?: string;
}

interface LocationItem {
  id: string;
  name: string;
  kind: 'site' | 'group';
  parentId?: string;
  revision: number;
  prefix?: string;
  assetCount: number;
  numbersIssued?: boolean;
  archivedAt?: string;
}

function expectContract(response: TestResponse, status: number, schema: ContractSchemaName): void {
  expect(response.status, JSON.stringify(response.body)).toBe(status);
  expect(contract.validate(schema, response.body), JSON.stringify(response.body)).toEqual({
    valid: true,
  });
}

function code(response: TestResponse): string {
  return (response.body as { code?: string }).code ?? '';
}

describe('organisation du parc : règles pures', () => {
  it('émet des références QR opaques de 80 bits et normalise la saisie', () => {
    const references = new Set(Array.from({ length: 200 }, () => generateLabelReference()));
    expect(references.size).toBe(200);
    for (const reference of references) {
      expect(reference).toMatch(/^DTSM-[0-9A-HJKMNP-TV-Z]{16}$/);
    }
    expect(normalizeLabelReference(' dtsm-7k3qx9w2pl4m0abc ')).toBe('DTSM-7K3QX9W2P14M0ABC');
    expect(normalizeLabelReference('DTSM7K3QX9W2PL4MOABC')).toBe('DTSM-7K3QX9W2P14M0ABC');
    expect(normalizeLabelReference('DTSM-UUUUUUUUUUUUUUUU')).toBeNull();
    expect(normalizeLabelReference('GAR-PC-0001')).toBeNull();
  });

  it('normalise étiquettes, recherche et adresses', () => {
    expect(normalizeTags(['Portable', 'portable', ' Comptabilité ', 'Garantie 2027'])).toEqual([
      'comptabilité',
      'garantie-2027',
      'portable',
    ]);
    expect(() => normalizeTags(['x'])).toThrow();
    expect(() => normalizeTags(Array.from({ length: 21 }, (_, index) => `tag-${index}`))).toThrow();
    expect(fold('Comptabilité Œuvre')).toBe('comptabilite ouvre');
    expect(normalizeAddress('::ffff:192.168.1.20')).toBe('192.168.1.20');
    expect(normalizeAddress('::1')).toBe('::1');
    expect(normalizeAddress('n importe quoi')).toBe('0.0.0.0');
  });
});

describe.skipIf(!databaseConfigured)('organisation du parc : migration 0004', () => {
  it('reprend en affectation ouverte le groupe du code d’enrôlement de chaque poste existant', async () => {
    const environment = createTestEnvironment();
    const partial = mkdtempSync(join(tmpdir(), 'dts-edge-0003-'));
    try {
      for (const name of [
        '0001_serveur_minimal.sql',
        '0002_historique_mesures.sql',
        '0003_presence_alertes.sql',
      ]) {
        copyFileSync(join(defaultMigrationsDirectory(), name), join(partial, name));
      }
      await migrate(environment.config.database, partial);
      const [org, server, site, group, invitation, demand, asset, installation] = Array.from(
        { length: 8 },
        () => randomUUID(),
      );
      const installedAt = new Date('2026-12-20T08:00:00Z');
      const statements: [string, unknown[]][] = [
        [
          "INSERT INTO serveur (id, version, mode, installe_le, statut) VALUES ($1, '0.5.4', 'windows', now(), 'active')",
          [server],
        ],
        [
          "INSERT INTO organisation (id, nom, statut, cree_le) VALUES ($1, 'Org', 'active', now())",
          [org],
        ],
        [
          "INSERT INTO site (org_id, id, serveur_id, prefixe, nom, fuseau) VALUES ($1, $2, $3, 'DTS', 'Site', 'UTC')",
          [org, site, server],
        ],
        [
          "INSERT INTO groupe (org_id, id, site_id, nom) VALUES ($1, $2, $3, 'Postes')",
          [org, group, site],
        ],
        [
          'INSERT INTO invitation (org_id, id, groupe_id, empreinte, expire_le, consommee_le) VALUES ($1, $2, $3, $4, now(), now())',
          [org, invitation, group, randomBytes(32)],
        ],
        [
          "INSERT INTO demande (org_id, id, invitation_id, empreinte_cle, cree_le, statut, cle_publique) VALUES ($1, $2, $3, $4, now(), 'completed', $5)",
          [org, demand, invitation, randomBytes(32), randomBytes(91)],
        ],
        [
          "INSERT INTO bien (org_id, id, numero, nom, statut) VALUES ($1, $2, 'DTS-PC-0001', 'PC-1', 'active')",
          [org, asset],
        ],
        [
          "INSERT INTO installation (org_id, id, bien_id, demande_id, serveur_id, version, statut, installe_le) VALUES ($1, $2, $3, $4, $5, '0.4.14', 'active', $6)",
          [org, installation, asset, demand, server, installedAt],
        ],
      ];
      for (const [text, values] of statements) {
        await ownerQuery(environment.config, text, values);
      }

      const report = await migrate(environment.config.database, defaultMigrationsDirectory());
      expect(report.applied).toEqual(['0004_organisation_parc']);
      const assignments = await ownerQuery<{
        groupe_id: string;
        debut: Date;
        fin: Date | null;
        motif: string;
        auteur: string;
      }>(environment.config, 'SELECT groupe_id, debut, fin, motif, auteur FROM affectation');
      expect(assignments).toEqual([
        { groupe_id: group, debut: installedAt, fin: null, motif: 'Enrôlement', auteur: 'server' },
      ]);
      const assets = await ownerQuery<{ cycle: string; nom_personnalise: boolean }>(
        environment.config,
        'SELECT cycle, nom_personnalise FROM bien',
      );
      expect(assets).toEqual([{ cycle: 'inService', nom_personnalise: false }]);
    } finally {
      rmSync(partial, { recursive: true, force: true });
      await environment.dispose();
    }
  }, 60_000);
});

describe.skipIf(!databaseConfigured)('organisation du parc (PostgreSQL et TLS réels)', () => {
  let environment: TestEnvironment;
  let server: RunningEdgeServer;
  const clock = new TestClock();
  let ca: string;
  let token: string;
  let primary: string;
  let dts: { id: string; revision: number };
  let garoua: LocationItem;
  let maroua: LocationItem;
  let comptabilite: LocationItem;
  let informatique: LocationItem;
  let administration: LocationItem;
  let agent: Agent;
  let manual: AssetItem;

  const admin = (
    method: string,
    path: string,
    body?: unknown,
    headers: Record<string, string> = {},
  ) => adminRequest(server.runtime.ports.admin, method, path, token, body, headers);
  const inDts = (
    method: string,
    path: string,
    body?: unknown,
    headers: Record<string, string> = {},
  ) => admin(method, path, body, { 'X-Organization-Id': dts.id, ...headers });
  const matching = (revision: number) => ({ 'If-Match': `"${revision}"` });

  async function enroll(
    organizationId: string,
    body: { groupId?: string; assetId?: string },
  ): Promise<Agent> {
    const invitation = await admin('POST', '/admin/v1/invitations', body, {
      'X-Organization-Id': organizationId,
    });
    expect(invitation.status, JSON.stringify(invitation.body)).toBe(201);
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
    expectContract(response, 201, 'Enrollment');
    const enrolled = response.body as {
      installationId: string;
      assetId: string;
      assetNumber: string;
      organizationId: string;
      certificate: string;
    };
    return {
      installationId: enrolled.installationId,
      assetId: enrolled.assetId,
      assetNumber: enrolled.assetNumber,
      organizationId: enrolled.organizationId,
      identity: { cert: enrolled.certificate, key: key.privateKeyPem },
      sequence: 0,
    };
  }

  function contact(target: Agent): Promise<TestResponse> {
    return agentRequest(server.runtime.ports.agent, 'POST', '/edge/v1/agent/contact', {
      ca,
      identity: target.identity,
      body: {
        sentAt: clock.now().toISOString(),
        agentVersion: '0.4.15',
        policyRevision: 1,
        queueDepth: 0,
      },
    });
  }

  async function batch(target: Agent, payload: unknown): Promise<void> {
    target.sequence += 1;
    const response = await agentRequest(
      server.runtime.ports.agent,
      'POST',
      '/edge/v1/agent/batches',
      {
        ca,
        identity: target.identity,
        body: {
          batches: [
            { id: randomUUID(), sequence: String(target.sequence), schemaVersion: 1, payload },
          ],
        },
      },
    );
    expect(response.status, JSON.stringify(response.body)).toBe(200);
  }

  async function inventory(target: Agent, hostName: string): Promise<void> {
    clock.advance(MINUTE);
    await batch(target, {
      kind: 'inventory',
      snapshot: {
        observedAt: clock.now().toISOString(),
        coverage: 'complete',
        hostName,
        items: [
          {
            kind: 'network',
            label: 'Ethernet',
            mac: 'AA:BB:CC:11:22:33',
            addresses: ['192.168.1.21'],
            health: 'normal',
          },
        ],
      },
    });
  }

  async function cpu(target: Agent, value: number): Promise<void> {
    const end = clock.now().getTime();
    await batch(target, {
      kind: 'measurements',
      observations: Array.from({ length: 7 }, (_, index) => ({
        metric: 'cpu.usage',
        component: 'system',
        measuredAt: new Date(end - (6 - index) * MINUTE).toISOString(),
        unit: 'percent',
        quality: 'valid',
        value,
      })),
    });
  }

  async function asset(id: string, organization = dts.id): Promise<AssetItem> {
    const response = await admin('GET', `/admin/v1/assets/${id}`, undefined, {
      'X-Organization-Id': organization,
    });
    expectContract(response, 200, 'Asset');
    expect(response.headers.etag).toBe(`"${(response.body as AssetItem).revision}"`);
    return response.body as AssetItem;
  }

  async function locations(includeArchived = false): Promise<LocationItem[]> {
    const response = await inDts('GET', `/admin/v1/locations?includeArchived=${includeArchived}`);
    expectContract(response, 200, 'LocationPage');
    return (response.body as { items: LocationItem[] }).items;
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
    primary = server.runtime.context.organizationId;
  }, 120_000);

  afterAll(async () => {
    await server?.close();
    await environment?.dispose();
  }, 60_000);

  it('crée une organisation avec sa politique et ses règles, sous contrôle de version', async () => {
    const before = await admin('GET', '/admin/v1/organizations');
    expectContract(before, 200, 'OrganizationPage');
    expect((before.body as { items: { id: string }[] }).items.map((item) => item.id)).toEqual([
      primary,
    ]);

    const created = await admin('POST', '/admin/v1/organizations', { name: '  DTS   SARL ' });
    expectContract(created, 201, 'Organization');
    expect(created.body).toMatchObject({
      name: 'DTS SARL',
      status: 'active',
      siteCount: 0,
      revision: 1,
    });
    expect(created.headers.etag).toBe('"1"');
    dts = created.body as { id: string; revision: number };

    expect(code(await admin('POST', '/admin/v1/organizations', { name: 'dts sarl' }))).toBe(
      'ORGANIZATION_NAME_TAKEN',
    );
    expect((await admin('PUT', `/admin/v1/organizations/${dts.id}`, { name: 'DTS' })).status).toBe(
      428,
    );
    expect(
      (await admin('PUT', `/admin/v1/organizations/${dts.id}`, { name: 'DTS' }, matching(9)))
        .status,
    ).toBe(412);
    const renamed = await admin(
      'PUT',
      `/admin/v1/organizations/${dts.id}`,
      { name: 'DTS SARL Cameroun' },
      matching(1),
    );
    expectContract(renamed, 200, 'Organization');
    dts = renamed.body as { id: string; revision: number };
    expect(dts.revision).toBe(2);

    const rules = await inDts('GET', '/admin/v1/rules');
    expectContract(rules, 200, 'RuleList');
    expect((rules.body as { items: unknown[] }).items).toHaveLength(7);
    expect(
      code(await admin('GET', '/admin/v1/rules', undefined, { 'X-Organization-Id': randomUUID() })),
    ).toBe('ORGANIZATION_UNKNOWN');
  });

  it('crée l’arborescence sites et groupes de l’exemple du cahier des charges', async () => {
    const site = (name: string, prefix: string) =>
      inDts('POST', '/admin/v1/sites', { name, prefix, timeZone: 'Africa/Douala' });
    const g = await site('Agence Garoua', 'GAR');
    expectContract(g, 201, 'Location');
    garoua = g.body as LocationItem;
    expect(garoua).toMatchObject({
      kind: 'site',
      prefix: 'GAR',
      assetCount: 0,
      numbersIssued: false,
    });
    maroua = (await site('Agence Maroua', 'MAR')).body as LocationItem;
    expect(code(await site('Autre Garoua', 'GAR'))).toBe('PREFIX_TAKEN');
    expect(
      (
        await inDts('POST', '/admin/v1/sites', {
          name: 'X',
          prefix: 'XX',
          timeZone: 'Mars/Olympus',
        })
      ).status,
    ).toBe(400);
    expect(
      (await inDts('POST', '/admin/v1/sites', { name: 'X', prefix: 'x-y', timeZone: 'UTC' }))
        .status,
    ).toBe(400);

    const group = async (name: string, siteId: string) => {
      const response = await inDts('POST', '/admin/v1/groups', { name, siteId });
      expectContract(response, 201, 'Location');
      return response.body as LocationItem;
    };
    comptabilite = await group('Comptabilité', garoua.id);
    informatique = await group('Informatique', garoua.id);
    administration = await group('Administration', maroua.id);
    expect(
      code(await inDts('POST', '/admin/v1/groups', { name: 'Comptabilité', siteId: garoua.id })),
    ).toBe('GROUP_NAME_TAKEN');

    const items = await locations();
    expect(items.filter((item) => item.kind === 'site').map((item) => item.name)).toEqual([
      'Agence Garoua',
      'Agence Maroua',
    ]);
    expect(items.filter((item) => item.parentId === garoua.id).map((item) => item.name)).toEqual([
      'Comptabilité',
      'Informatique',
    ]);
    const primaryLocations = await admin('GET', '/admin/v1/locations');
    expect(
      (primaryLocations.body as { items: LocationItem[] }).items.map((item) => item.name),
    ).toEqual(['Site principal', 'Postes']);
  });

  it('enrôle un agent dans l’organisation et le site du code : numéro GAR, politique et affectation', async () => {
    agent = await enroll(dts.id, { groupId: comptabilite.id });
    expect(agent.organizationId).toBe(dts.id);
    expect(agent.assetNumber).toBe('GAR-PC-0001');
    expect((await contact(agent)).status).toBe(200);

    const item = await asset(agent.assetId);
    expect(item).toMatchObject({
      assetNumber: 'GAR-PC-0001',
      groupId: comptabilite.id,
      siteId: garoua.id,
      agent: 'online',
      lifecycle: 'inService',
      tags: [],
      maintenance: false,
    });
    const list = await inDts('GET', '/admin/v1/assets');
    expectContract(list, 200, 'AssetPage');
    expect((list.body as { items: AssetItem[] }).items.map((entry) => entry.id)).toEqual([
      agent.assetId,
    ]);
    const elsewhere = await admin('GET', '/admin/v1/assets');
    expect((elsewhere.body as { items: AssetItem[] }).items).toEqual([]);
    expect((await admin('GET', `/admin/v1/assets/${agent.assetId}`)).status).toBe(404);

    const history = await inDts('GET', `/admin/v1/assets/${agent.assetId}/assignments`);
    expectContract(history, 200, 'AssignmentPage');
    expect((history.body as { items: unknown[] }).items).toEqual([
      expect.objectContaining({
        groupName: 'Comptabilité',
        siteName: 'Agence Garoua',
        actor: 'server',
        reason: 'Enrôlement',
      }),
    ]);
    const prefixLocked = (await locations()).find((entry) => entry.id === garoua.id);
    expect(prefixLocked?.numbersIssued).toBe(true);
    expect(
      code(
        await inDts(
          'PUT',
          `/admin/v1/sites/${garoua.id}`,
          { name: 'Agence de Garoua', prefix: 'GRA', timeZone: 'Africa/Douala' },
          matching(prefixLocked?.revision ?? 0),
        ),
      ),
    ).toBe('PREFIX_LOCKED');
    const renamedSite = await inDts(
      'PUT',
      `/admin/v1/sites/${garoua.id}`,
      {
        name: 'Agence de Garoua',
        prefix: 'GAR',
        timeZone: 'Africa/Douala',
        latitude: 9.3,
        longitude: 13.4,
      },
      matching(prefixLocked?.revision ?? 0),
    );
    expectContract(renamedSite, 200, 'Location');
    expect(renamedSite.body).toMatchObject({
      name: 'Agence de Garoua',
      latitude: 9.3,
      longitude: 13.4,
    });
  });

  it('renomme le poste sans changer son numéro ; l’inventaire ne remplace plus un nom choisi', async () => {
    await inventory(agent, 'DESKTOP-1QH6UK8');
    let item = await asset(agent.assetId);
    expect(item).toMatchObject({ name: 'DESKTOP-1QH6UK8', hostname: 'DESKTOP-1QH6UK8' });

    const renamed = await inDts(
      'PUT',
      `/admin/v1/assets/${agent.assetId}`,
      { name: 'PC-COMPTA-01', tags: ['Portable', 'Comptabilité'] },
      matching(item.revision),
    );
    expectContract(renamed, 200, 'Asset');
    expect(renamed.body).toMatchObject({
      assetNumber: 'GAR-PC-0001',
      name: 'PC-COMPTA-01',
      tags: ['comptabilité', 'portable'],
    });
    expect(
      (
        await inDts(
          'PUT',
          `/admin/v1/assets/${agent.assetId}`,
          { name: 'Autre', tags: [] },
          matching(item.revision),
        )
      ).status,
    ).toBe(412);
    expect(
      code(
        await inDts(
          'PUT',
          `/admin/v1/assets/${agent.assetId}`,
          { name: 'PC-COMPTA-01', serial: 'SAISI', tags: ['portable', 'comptabilité'] },
          matching((renamed.body as AssetItem).revision),
        ),
      ),
    ).toBe('SERIAL_FROM_AGENT');

    await inventory(agent, 'DESKTOP-RENOMME');
    item = await asset(agent.assetId);
    expect(item).toMatchObject({ name: 'PC-COMPTA-01', hostname: 'DESKTOP-RENOMME' });

    const events = await inDts('GET', `/admin/v1/assets/${agent.assetId}/events`);
    expectContract(events, 200, 'AssetEventPage');
    expect(
      (events.body as { items: { kind: string; detail: Record<string, string> }[] }).items,
    ).toEqual([
      expect.objectContaining({
        kind: 'renamed',
        detail: { from: 'DESKTOP-1QH6UK8', to: 'PC-COMPTA-01' },
      }),
      expect.objectContaining({ kind: 'registered', detail: { to: 'GAR-PC-0001' } }),
    ]);
  });

  it('recherche par nom sans accent, étiquette, nom Windows, numéro et adresse MAC', async () => {
    const search = async (query: string) => {
      const response = await inDts('GET', `/admin/v1/assets?${query}`);
      expectContract(response, 200, 'AssetPage');
      return (response.body as { items: AssetItem[] }).items.map((item) => item.assetNumber);
    };
    expect(await search('q=comptabilite')).toEqual(['GAR-PC-0001']);
    expect(await search('q=desktop-renomme')).toEqual(['GAR-PC-0001']);
    expect(await search('q=gar-pc')).toEqual(['GAR-PC-0001']);
    expect(await search('q=aa-bb-cc-11')).toEqual(['GAR-PC-0001']);
    expect(await search('q=introuvable')).toEqual([]);
    expect(await search('tag=Portable')).toEqual(['GAR-PC-0001']);
    expect(await search(`siteId=${maroua.id}`)).toEqual([]);
    const tags = await inDts('GET', '/admin/v1/tags');
    expectContract(tags, 200, 'TagList');
    expect(tags.body).toEqual({ items: ['comptabilité', 'portable'] });
  });

  it('déplace le poste avec motif et responsable ; l’historique n’est jamais réécrit', async () => {
    let item = await asset(agent.assetId);
    const moved = await inDts(
      'POST',
      `/admin/v1/assets/${agent.assetId}/assignments`,
      {
        groupId: informatique.id,
        reason: 'Mutation au service informatique',
        responsible: 'Awa Bello',
      },
      matching(item.revision),
    );
    expectContract(moved, 200, 'Asset');
    expect(moved.body).toMatchObject({ groupId: informatique.id, responsible: 'Awa Bello' });
    item = moved.body as AssetItem;

    const same = await inDts(
      'POST',
      `/admin/v1/assets/${agent.assetId}/assignments`,
      { groupId: informatique.id, reason: 'Sans changement', responsible: 'Awa Bello' },
      matching(item.revision),
    );
    expect((same.body as AssetItem).revision).toBe(item.revision);

    const toMaroua = await inDts(
      'POST',
      `/admin/v1/assets/${agent.assetId}/assignments`,
      { groupId: administration.id, reason: 'Prêt à l’agence de Maroua' },
      matching(item.revision),
    );
    expect(toMaroua.body).toMatchObject({ assetNumber: 'GAR-PC-0001', siteId: maroua.id });
    expect((toMaroua.body as AssetItem).responsible).toBeUndefined();

    const history = await inDts('GET', `/admin/v1/assets/${agent.assetId}/assignments`);
    const entries = (
      history.body as {
        items: { groupName: string; endedAt?: string; responsible?: string; reason: string }[];
      }
    ).items;
    expect(entries.map((entry) => entry.groupName)).toEqual([
      'Administration',
      'Informatique',
      'Comptabilité',
    ]);
    expect(entries[0]?.endedAt).toBeUndefined();
    expect(entries.slice(1).every((entry) => entry.endedAt !== undefined)).toBe(true);
    expect(entries[1]).toMatchObject({
      responsible: 'Awa Bello',
      reason: 'Mutation au service informatique',
    });
    const open = await ownerQuery<{ count: string }>(
      environment.config,
      'SELECT count(*) AS count FROM affectation WHERE bien_id = $1 AND fin IS NULL',
      [agent.assetId],
    );
    expect(open[0]?.count).toBe('1');
  });

  it('archive, restaure et supprime groupes et sites selon leur usage', async () => {
    let items = await locations();
    const busy = items.find((entry) => entry.id === administration.id);
    expect(busy?.assetCount).toBe(1);
    expect(
      code(
        await inDts(
          'POST',
          `/admin/v1/groups/${administration.id}/archive`,
          undefined,
          matching(busy?.revision ?? 0),
        ),
      ),
    ).toBe('GROUP_NOT_EMPTY');

    const empty = items.find((entry) => entry.id === comptabilite.id);
    const archived = await inDts(
      'POST',
      `/admin/v1/groups/${comptabilite.id}/archive`,
      undefined,
      matching(empty?.revision ?? 0),
    );
    expectContract(archived, 200, 'Location');
    expect((archived.body as LocationItem).archivedAt).toBeDefined();
    expect(
      code(
        await admin(
          'POST',
          '/admin/v1/invitations',
          { groupId: comptabilite.id },
          { 'X-Organization-Id': dts.id },
        ),
      ),
    ).toBe('GROUP_UNKNOWN');
    expect((await locations()).some((entry) => entry.id === comptabilite.id)).toBe(false);
    expect((await locations(true)).some((entry) => entry.id === comptabilite.id)).toBe(true);
    expect(
      code(
        await inDts(
          'DELETE',
          `/admin/v1/groups/${comptabilite.id}`,
          undefined,
          matching((archived.body as LocationItem).revision),
        ),
      ),
    ).toBe('GROUP_IN_USE');
    const restored = await inDts(
      'POST',
      `/admin/v1/groups/${comptabilite.id}/restore`,
      undefined,
      matching((archived.body as LocationItem).revision),
    );
    expect((restored.body as LocationItem).archivedAt).toBeUndefined();

    const direction = (
      await inDts('POST', '/admin/v1/groups', { name: 'Direction', siteId: garoua.id })
    ).body as LocationItem;
    expect(
      (await inDts('DELETE', `/admin/v1/groups/${direction.id}`, undefined, matching(1))).status,
    ).toBe(204);

    const moved = await inDts(
      'PUT',
      `/admin/v1/groups/${informatique.id}`,
      { name: 'Informatique', siteId: maroua.id },
      matching(informatique.revision),
    );
    expect(moved.body).toMatchObject({ parentId: maroua.id, revision: informatique.revision + 1 });

    items = await locations();
    const site = items.find((entry) => entry.id === garoua.id);
    expect(
      code(
        await inDts(
          'POST',
          `/admin/v1/sites/${garoua.id}/archive`,
          undefined,
          matching(site?.revision ?? 0),
        ),
      ),
    ).toBe('SITE_NOT_EMPTY');
    const yaounde = (
      await inDts('POST', '/admin/v1/sites', {
        name: 'Agence Yaoundé',
        prefix: 'YDE',
        timeZone: 'Africa/Douala',
      })
    ).body as LocationItem;
    expect(
      (await inDts('DELETE', `/admin/v1/sites/${yaounde.id}`, undefined, matching(1))).status,
    ).toBe(204);
  });

  it('suspend les alertes en maintenance jusqu’à la fin prévue, puis reprend la supervision', async () => {
    let item = await asset(agent.assetId);
    const until = new Date(clock.now().getTime() + 10 * MINUTE).toISOString();
    expect(
      (
        await inDts(
          'POST',
          `/admin/v1/assets/${agent.assetId}/lifecycle`,
          { lifecycle: 'inService', reason: 'x', maintenanceUntil: until },
          matching(item.revision),
        )
      ).status,
    ).toBe(400);
    const maintenance = await inDts(
      'POST',
      `/admin/v1/assets/${agent.assetId}/lifecycle`,
      { lifecycle: 'maintenance', reason: 'Remplacement du disque', maintenanceUntil: until },
      matching(item.revision),
    );
    expectContract(maintenance, 200, 'Asset');
    expect(maintenance.body).toMatchObject({
      lifecycle: 'maintenance',
      maintenance: true,
      maintenanceUntil: until,
    });

    clock.advance(MINUTE);
    expect((await contact(agent)).status).toBe(200);
    await cpu(agent, 99);
    await runEvaluation(server.runtime);
    const silent = await inDts('GET', `/admin/v1/incidents?assetId=${agent.assetId}`);
    expect((silent.body as { items: unknown[] }).items).toEqual([]);

    clock.advance(10 * MINUTE);
    expect((await contact(agent)).status).toBe(200);
    await cpu(agent, 99);
    await runEvaluation(server.runtime);
    item = await asset(agent.assetId);
    expect(item).toMatchObject({ lifecycle: 'inService', maintenance: false });
    expect(item.maintenanceUntil).toBeUndefined();
    const opened = await inDts('GET', `/admin/v1/incidents?assetId=${agent.assetId}`);
    expect(
      (opened.body as { items: { ruleCode: string }[] }).items.map((entry) => entry.ruleCode),
    ).toEqual(['cpu.high']);
    const events = (await inDts('GET', `/admin/v1/assets/${agent.assetId}/events`)).body as {
      items: { kind: string; actor: string; detail: Record<string, string> }[];
    };
    expect(events.items[0]).toMatchObject({
      kind: 'lifecycle',
      actor: 'server',
      detail: { lifecycle: 'inService' },
    });
  });

  it('émet, réimprime et remplace l’étiquette QR ; une ancienne étiquette est reconnue comme remplacée', async () => {
    expect(code(await inDts('GET', `/admin/v1/assets/${agent.assetId}/labels`))).toBe('LABEL_NONE');
    const issued = await inDts('POST', `/admin/v1/assets/${agent.assetId}/labels`);
    expectContract(issued, 201, 'QrReference');
    const first = issued.body as {
      reference: string;
      assetNumber: string;
      assetName: string;
      organizationName: string;
    };
    expect(first).toMatchObject({
      assetNumber: 'GAR-PC-0001',
      assetName: 'PC-COMPTA-01',
      organizationName: 'DTS SARL Cameroun',
    });
    const reprint = await inDts('GET', `/admin/v1/assets/${agent.assetId}/labels`);
    expect((reprint.body as { reference: string }).reference).toBe(first.reference);

    const lookup = await admin('POST', '/admin/v1/labels/lookup', {
      reference: ` ${first.reference.toLowerCase()} `,
    });
    expectContract(lookup, 200, 'LabelResolution');
    expect(lookup.body).toMatchObject({
      status: 'active',
      assetId: agent.assetId,
      organizationId: dts.id,
    });
    expect(
      (
        await admin(
          'POST',
          '/admin/v1/labels/lookup',
          { reference: first.reference },
          { 'X-Organization-Id': primary },
        )
      ).status,
    ).toBe(404);

    const replaced = await inDts('POST', `/admin/v1/assets/${agent.assetId}/labels`);
    const second = replaced.body as { reference: string };
    expect(second.reference).not.toBe(first.reference);
    const old = await admin('POST', '/admin/v1/labels/lookup', { reference: first.reference });
    expect(old.body).toMatchObject({ status: 'revoked', assetNumber: 'GAR-PC-0001' });
    expect((old.body as { revokedAt?: string }).revokedAt).toBeDefined();
    expect((await asset(agent.assetId)).labelReference).toBe(second.reference);
    const found = await inDts('GET', `/admin/v1/assets?q=${encodeURIComponent(second.reference)}`);
    expect((found.body as { items: AssetItem[] }).items.map((entry) => entry.id)).toEqual([
      agent.assetId,
    ]);
    expect(
      code(await admin('POST', '/admin/v1/labels/lookup', { reference: 'DTSM-0000000000000000' })),
    ).toBe('LABEL_UNKNOWN');
  });

  it('enregistre un équipement sans agent, puis le réenrôle en conservant numéro et historique', async () => {
    const created = await inDts('POST', '/admin/v1/assets', {
      name: 'PC accueil',
      groupId: administration.id,
      serial: 'SN-123',
      responsible: 'Accueil',
      tags: ['Accueil'],
      lifecycle: 'inStock',
    });
    expectContract(created, 201, 'Asset');
    manual = created.body as AssetItem;
    expect(manual).toMatchObject({
      assetNumber: 'MAR-PC-0001',
      agent: 'notEnrolled',
      lifecycle: 'inStock',
      serial: 'SN-123',
      responsible: 'Accueil',
      tags: ['accueil'],
    });
    const serial = await inDts(
      'PUT',
      `/admin/v1/assets/${manual.id}`,
      { name: 'PC accueil', serial: 'SN-456', tags: ['accueil'] },
      matching(manual.revision),
    );
    expect(serial.body).toMatchObject({ serial: 'SN-456' });

    clock.advance(MINUTE);
    const reenrolled = await enroll(dts.id, { assetId: manual.id });
    expect(reenrolled.assetId).toBe(manual.id);
    expect(reenrolled.assetNumber).toBe('MAR-PC-0001');
    expect(
      code(
        await admin(
          'POST',
          '/admin/v1/invitations',
          { assetId: manual.id },
          { 'X-Organization-Id': dts.id },
        ),
      ),
    ).toBe('ASSET_ALREADY_ENROLLED');
    const item = await asset(manual.id);
    expect(item).toMatchObject({
      name: 'PC accueil',
      groupId: administration.id,
      responsible: 'Accueil',
    });
    const events = (await inDts('GET', `/admin/v1/assets/${manual.id}/events`)).body as {
      items: { kind: string }[];
    };
    expect(events.items.map((entry) => entry.kind)).toEqual(['reenrolled', 'registered']);
  });

  it('réforme un poste : agent révoqué, affectation et incidents clos, refus inscrit, définitif', async () => {
    const item = await asset(agent.assetId);
    const retired = await inDts(
      'POST',
      `/admin/v1/assets/${agent.assetId}/lifecycle`,
      { lifecycle: 'retired', reason: 'Carte mère hors service' },
      matching(item.revision),
    );
    expectContract(retired, 200, 'Asset');
    expect(retired.body).toMatchObject({
      lifecycle: 'retired',
      agent: 'revoked',
      assetNumber: 'GAR-PC-0001',
    });
    expect((retired.body as AssetItem).groupId).toBeUndefined();
    const refused = await contact(agent);
    expect(code(refused)).toBe('AGENT_REVOKED');
    const incidents = await inDts('GET', `/admin/v1/incidents?assetId=${agent.assetId}`);
    expect(
      (incidents.body as { items: { state: string }[] }).items.map((entry) => entry.state),
    ).toEqual(['closed']);

    const visible = await inDts('GET', '/admin/v1/assets');
    expect((visible.body as { items: AssetItem[] }).items.map((entry) => entry.id)).toEqual([
      manual.id,
    ]);
    const all = await inDts('GET', '/admin/v1/assets?includeRetired=true');
    expect((all.body as { items: AssetItem[] }).items).toHaveLength(2);
    expect(
      code(
        await inDts(
          'POST',
          `/admin/v1/assets/${agent.assetId}/lifecycle`,
          { lifecycle: 'inService', reason: 'Retour' },
          matching((retired.body as AssetItem).revision),
        ),
      ),
    ).toBe('ASSET_RETIRED');

    const number = await inDts('POST', '/admin/v1/assets', {
      name: 'Remplaçant',
      groupId: informatique.id,
    });
    expect((number.body as AssetItem).assetNumber).toBe('MAR-PC-0002');
  });

  it('inscrit les agents inconnus sans secret, regroupés, sans les admettre', async () => {
    for (let attempt = 0; attempt < 2; attempt += 1) {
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
            invitationCode: 'ABCD-EFGH-JKMN-PQRS',
            certificateRequest: await key.certificateRequest(requestId),
          },
        },
      );
      expect(code(response)).toBe('INVITATION_INVALID');
    }
    const stranger = await agentRequest(
      server.runtime.ports.agent,
      'POST',
      '/edge/v1/agent/contact',
      {
        ca,
        identity: await foreignIdentity('inconnu'),
        body: {
          sentAt: clock.now().toISOString(),
          agentVersion: '0.4.15',
          policyRevision: 1,
          queueDepth: 0,
        },
      },
    );
    expect(stranger.status).toBe(401);
    // L'inscription du refus précoce n'attend pas la réponse : on laisse l'écriture se terminer.
    await new Promise((resolve) => setTimeout(resolve, 200));

    const response = await admin('GET', '/admin/v1/refusals');
    expectContract(response, 200, 'RefusalPage');
    const items = (
      response.body as { items: { kind: string; reason: string; address: string; count: number }[] }
    ).items;
    expect(items).toEqual(
      expect.arrayContaining([
        expect.objectContaining({
          kind: 'enrollment',
          reason: 'codeUnknown',
          address: '127.0.0.1',
          count: 2,
        }),
        expect.objectContaining({
          kind: 'connection',
          reason: 'unknownAuthority',
          address: '127.0.0.1',
          count: 1,
        }),
        expect.objectContaining({ kind: 'connection', reason: 'assetRetired', count: 1 }),
      ]),
    );
    const stored = await ownerQuery<{ machine: string | null }>(
      environment.config,
      'SELECT machine FROM refus',
    );
    expect(stored.every((row) => row.machine === null)).toBe(true);
  });

  it('archive ou supprime une organisation seulement si ses règles le permettent', async () => {
    expect(
      code(
        await admin(
          'POST',
          `/admin/v1/organizations/${dts.id}/archive`,
          undefined,
          matching(dts.revision),
        ),
      ),
    ).toBe('ORGANIZATION_NOT_EMPTY');
    const primaryOrg = (await admin('GET', '/admin/v1/organizations')).body as {
      items: { id: string; revision: number }[];
    };
    const main = primaryOrg.items.find((entry) => entry.id === primary);
    expect(
      code(
        await admin(
          'POST',
          `/admin/v1/organizations/${primary}/archive`,
          undefined,
          matching(main?.revision ?? 1),
        ),
      ),
    ).toBe('ORGANIZATION_PRIMARY');

    const empty = (await admin('POST', '/admin/v1/organizations', { name: 'Vide' })).body as {
      id: string;
    };
    expect(
      (await admin('DELETE', `/admin/v1/organizations/${empty.id}`, undefined, matching(1))).status,
    ).toBe(204);
    expect((await admin('GET', '/admin/v1/organizations')).body).toMatchObject({
      items: expect.not.arrayContaining([expect.objectContaining({ id: empty.id })]),
    });

    const client = (await admin('POST', '/admin/v1/organizations', { name: 'Client archivé' }))
      .body as { id: string };
    const site = (
      await admin(
        'POST',
        '/admin/v1/sites',
        { name: 'Siège', prefix: 'CLI', timeZone: 'UTC' },
        { 'X-Organization-Id': client.id },
      )
    ).body as LocationItem;
    expect(
      code(await admin('DELETE', `/admin/v1/organizations/${client.id}`, undefined, matching(1))),
    ).toBe('ORGANIZATION_IN_USE');
    await admin('POST', `/admin/v1/sites/${site.id}/archive`, undefined, {
      'X-Organization-Id': client.id,
      ...matching(1),
    });
    const archived = await admin(
      'POST',
      `/admin/v1/organizations/${client.id}/archive`,
      undefined,
      matching(1),
    );
    expectContract(archived, 200, 'Organization');
    expect(archived.body).toMatchObject({ status: 'archived', siteCount: 0 });
    expect(
      code(
        await admin(
          'POST',
          '/admin/v1/sites',
          { name: 'Nouveau', prefix: 'NEW', timeZone: 'UTC' },
          { 'X-Organization-Id': client.id },
        ),
      ),
    ).toBe('ORGANIZATION_ARCHIVED');
    const restored = await admin(
      'POST',
      `/admin/v1/organizations/${client.id}/restore`,
      undefined,
      matching(2),
    );
    expect(restored.body).toMatchObject({ status: 'active' });
  });
});
