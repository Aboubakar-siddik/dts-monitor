import { randomUUID } from 'node:crypto';
import { cpSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { Agent } from 'node:https';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { ContractValidator, type ContractSchemaName } from './contract/contract-validator';
import {
  MigrationError,
  defaultMigrationsDirectory,
  migrate,
  readMigrations,
} from './database/migrator';
import { type RunningEdgeServer, startEdgeServer } from './edge-server';
import {
  type ClientIdentity,
  TestKey,
  type TestResponse,
  adminRequest,
  agentRequest,
  firstCertificate,
  foreignIdentity,
} from './test-support/test-agent';
import {
  TEST_SERVER_NAMES,
  TestClock,
  type TestEnvironment,
  createTestEnvironment,
  databaseConfigured,
  ownerQuery,
} from './test-support/test-environment';

const contract = new ContractValidator();

function expectContract(response: TestResponse, status: number, schema: ContractSchemaName): void {
  expect(response.status, JSON.stringify(response.body)).toBe(status);
  const outcome = contract.validate(schema, response.body);
  expect(outcome, JSON.stringify(response.body)).toEqual({ valid: true });
}

function expectProblem(response: TestResponse, status: number, code: string): void {
  expect(response.status, JSON.stringify(response.body)).toBe(status);
  expect(response.headers['content-type']).toMatch(/^application\/problem\+json/);
  expect(contract.validate('Problem', response.body)).toEqual({ valid: true });
  expect((response.body as { code: string }).code).toBe(code);
}

/** Agent simulé : clé, demande et identité TLS obtenue après enrôlement. */
interface EnrolledAgent {
  requestId: string;
  key: TestKey;
  installationId: string;
  assetId: string;
  assetNumber: string;
  identity: ClientIdentity;
}

describe.skipIf(!databaseConfigured)('serveur local (PostgreSQL et TLS réels)', () => {
  let environment: TestEnvironment;
  let server: RunningEdgeServer;
  const clock = new TestClock();
  let ca: string;
  let agentPort: number;
  let adminPort: number;
  let token: string;

  beforeAll(async () => {
    environment = createTestEnvironment();
    server = await startEdgeServer(environment.config, {
      clock,
      serverNames: TEST_SERVER_NAMES,
      logger: false,
    });
    ca = server.runtime.pki.authorityPem;
    agentPort = server.runtime.ports.agent;
    adminPort = server.runtime.ports.admin;
    token = server.runtime.adminToken;
  }, 60_000);

  afterAll(async () => {
    await server?.close();
    await environment?.dispose();
  }, 60_000);

  const agent = (
    method: string,
    path: string,
    options: Omit<Parameters<typeof agentRequest>[3], 'ca'> = {},
  ) => agentRequest(agentPort, method, path, { ca, ...options });
  const admin = (method: string, path: string, body?: unknown) =>
    adminRequest(adminPort, method, path, token, body);

  async function invite(): Promise<string> {
    const response = await admin('POST', '/admin/v1/invitations', {});
    expect(response.status).toBe(201);
    return (response.body as { oneTimeCode: string }).oneTimeCode;
  }

  async function enroll(code?: string): Promise<EnrolledAgent> {
    const key = await TestKey.create();
    const requestId = randomUUID();
    const response = await agent('POST', '/edge/v1/enrollments', {
      body: {
        requestId,
        invitationCode: code ?? (await invite()),
        certificateRequest: await key.certificateRequest(requestId),
      },
    });
    expectContract(response, 201, 'Enrollment');
    const body = response.body as {
      installationId: string;
      assetId: string;
      assetNumber: string;
      certificate: string;
    };
    return {
      requestId,
      key,
      installationId: body.installationId,
      assetId: body.assetId,
      assetNumber: body.assetNumber,
      identity: { cert: body.certificate, key: key.privateKeyPem },
    };
  }

  describe('démarrage', () => {
    it('applique les migrations 0001 et 0002 et crée le contexte par défaut', async () => {
      expect(server.migrations.applied).toEqual([
        '0001_serveur_minimal',
        '0002_historique_mesures',
        '0003_presence_alertes',
        '0004_organisation_parc',
      ]);
      const rows = await ownerQuery<{ prefixe: string; version: string; parametres: unknown }>(
        environment.config,
        'SELECT s.prefixe, p.version, p.parametres FROM site s CROSS JOIN politique p WHERE p.active',
      );
      expect(rows).toEqual([
        {
          prefixe: 'DTS',
          version: '1',
          parametres: { heartbeatSeconds: 30, sampleSeconds: 60, inventoryHours: 24 },
        },
      ]);
    });

    it('le rôle applicatif ne peut pas modifier la structure du schéma', async () => {
      await expect(
        server.runtime.database.query('CREATE TABLE intrusion (id int)'),
      ).rejects.toMatchObject({
        code: '42501',
      });
    });

    it('répond à une connexion sans certificat client (vérification du serveur par l’agent)', async () => {
      expectProblem(await agent('GET', '/'), 404, 'NOT_FOUND');
    });
  });

  describe('administration locale', () => {
    it('exige le jeton et n’est pas exposée sur le port des agents', async () => {
      expectProblem(
        await adminRequest(adminPort, 'GET', '/admin/v1/status', undefined),
        401,
        'ADMIN_TOKEN_INVALID',
      );
      expectProblem(
        await adminRequest(adminPort, 'GET', '/admin/v1/status', 'x'.repeat(43)),
        401,
        'ADMIN_TOKEN_INVALID',
      );
      expectProblem(
        await agent('GET', '/admin/v1/status', { headers: { Authorization: `Bearer ${token}` } }),
        404,
        'NOT_FOUND',
      );
      expectProblem(
        await admin('POST', '/edge/v1/enrollments/challenges', { requestId: randomUUID() }),
        404,
        'NOT_FOUND',
      );
    });

    it('décrit l’état du serveur et l’empreinte à communiquer', async () => {
      const response = await admin('GET', '/admin/v1/status');
      expect(response.status).toBe(200);
      expect(response.body).toMatchObject({
        server: { version: '0.5.3', contractVersion: '0.6.0' },
        site: { prefix: 'DTS' },
        trust: { authorityFingerprint: server.runtime.pki.authorityFingerprint },
        database: { reachable: true, schemaVersion: 4 },
      });
    });

    it('crée un code d’enrôlement à usage unique de 15 minutes, jamais conservé en clair', async () => {
      const response = await admin('POST', '/admin/v1/invitations', {});
      expect(response.status).toBe(201);
      expect(response.headers['cache-control']).toBe('no-store');
      const body = response.body as {
        oneTimeCode: string;
        expiresAt: string;
        invitationId: string;
      };
      expect(body.oneTimeCode).toMatch(/^[2-9A-HJ-NP-Z]{4}(-[2-9A-HJ-NP-Z]{4}){3}$/);
      expect(new Date(body.expiresAt).getTime() - clock.now().getTime()).toBe(15 * 60_000);
      const stored = await ownerQuery<{ empreinte: Buffer }>(
        environment.config,
        'SELECT empreinte FROM invitation WHERE id = $1',
        [body.invitationId],
      );
      expect(stored[0]?.empreinte.toString('utf8')).not.toContain(
        body.oneTimeCode.replaceAll('-', ''),
      );
      expectProblem(
        await admin('POST', '/admin/v1/invitations', { groupId: randomUUID() }),
        404,
        'GROUP_UNKNOWN',
      );
    });
  });

  describe('enrôlement', () => {
    it('enrôle un poste : numéro de parc, certificat de 120 jours émis par l’autorité, politique initiale', async () => {
      const enrolled = await enroll();
      expect(enrolled.assetNumber).toMatch(/^DTS-PC-\d{4}$/);
      const certificate = firstCertificate(enrolled.identity.cert);
      expect(certificate.subject).toBe(`CN=${enrolled.installationId}`);
      expect(await certificate.verify({ publicKey: server.runtime.pki.authority.publicKey })).toBe(
        true,
      );
      expect(enrolled.identity.cert.match(/BEGIN CERTIFICATE/g)).toHaveLength(2);
      const installations = (await admin('GET', '/admin/v1/installations')).body as {
        installationId: string;
        state: string;
        agentVersion: string;
      }[];
      expect(
        installations.find((item) => item.installationId === enrolled.installationId),
      ).toMatchObject({
        state: 'unknown',
        agentVersion: '0.4.11-test',
      });
    });

    it('attribue des numéros de parc consécutifs', async () => {
      const first = await enroll();
      const second = await enroll();
      expect(Number(second.assetNumber.slice(-4))).toBe(Number(first.assetNumber.slice(-4)) + 1);
    });

    it('rejoue la même réponse pour le même requestId et refuse une autre clé', async () => {
      const code = await invite();
      const key = await TestKey.create();
      const requestId = randomUUID();
      const body = {
        requestId,
        invitationCode: code,
        certificateRequest: await key.certificateRequest(requestId),
      };
      const first = await agent('POST', '/edge/v1/enrollments', { body });
      const replay = await agent('POST', '/edge/v1/enrollments', { body });
      expectContract(replay, 201, 'Enrollment');
      expect(replay.body).toEqual(first.body);
      const other = await TestKey.create();
      expectProblem(
        await agent('POST', '/edge/v1/enrollments', {
          body: { ...body, certificateRequest: await other.certificateRequest(requestId) },
        }),
        409,
        'REQUEST_CONFLICT',
      );
    });

    it('refuse un code déjà utilisé, inconnu ou expiré, puis limite les essais par adresse', async () => {
      const code = await invite();
      await enroll(code);
      const expiring = await invite();
      clock.advance(16 * 60_000);
      const attempt = async (invitationCode: string) => {
        const key = await TestKey.create();
        const requestId = randomUUID();
        return agent('POST', '/edge/v1/enrollments', {
          body: {
            requestId,
            invitationCode,
            certificateRequest: await key.certificateRequest(requestId),
          },
        });
      };
      expectProblem(await attempt(code), 403, 'INVITATION_INVALID');
      expectProblem(await attempt('ABCD-EFGH-JKLM-NPQR'), 403, 'INVITATION_INVALID');
      expectProblem(await attempt(expiring), 403, 'INVITATION_INVALID');
      expectProblem(await attempt('court'), 403, 'INVITATION_INVALID');
      expectProblem(await attempt('ZZZZ-ZZZZ-ZZZZ-ZZZZ'), 403, 'INVITATION_INVALID');
      const blocked = await attempt(await invite());
      expectProblem(blocked, 429, 'TOO_MANY_REQUESTS');
      expect(Number(blocked.headers['retry-after'])).toBeGreaterThan(0);
      clock.advance(61_000);
      await enroll();
      const audit = await ownerQuery<{ resultat: string }>(
        environment.config,
        "SELECT resultat FROM audit_instance WHERE action = 'enrolement refuse'",
      );
      expect(audit.length).toBeGreaterThanOrEqual(5);
      expect(audit.map((row) => row.resultat).join(' ')).not.toContain('ZZZZ');
    });

    it('refuse une demande non conforme au contrat ou une demande PKCS#10 invalide, sans consommer le code', async () => {
      expectProblem(
        await agent('POST', '/edge/v1/enrollments', { body: { requestId: 'x' } }),
        400,
        'REQUEST_INVALID',
      );
      expectProblem(
        await agent('POST', '/edge/v1/enrollments', { rawBody: '{ invalide' }),
        400,
        'REQUEST_INVALID',
      );
      const code = await invite();
      expectProblem(
        await agent('POST', '/edge/v1/enrollments', {
          body: {
            requestId: randomUUID(),
            invitationCode: code,
            certificateRequest: 'pas une demande',
          },
        }),
        422,
        'CSR_INVALID',
      );
      await enroll(code);
    });

    it('reprend une demande par défi et preuve de possession ; défi à usage unique', async () => {
      const enrolled = await enroll();
      const challengeResponse = await agent('POST', '/edge/v1/enrollments/challenges', {
        body: { requestId: enrolled.requestId },
      });
      expectContract(challengeResponse, 201, 'Challenge');
      const { challenge } = challengeResponse.body as { challenge: string };
      const proof = await enrolled.key.sign(
        `DTS-ENROLLMENT-RESUME-V1\n${enrolled.requestId}\n${challenge}\n${server.runtime.pki.authorityFingerprint}`,
      );
      const resumed = await agent('POST', '/edge/v1/enrollments/resume', {
        body: { requestId: enrolled.requestId, challenge, proof },
      });
      expectContract(resumed, 200, 'Enrollment');
      expect((resumed.body as { installationId: string }).installationId).toBe(
        enrolled.installationId,
      );
      expect((resumed.body as { certificate: string }).certificate).toBe(enrolled.identity.cert);
      expectProblem(
        await agent('POST', '/edge/v1/enrollments/resume', {
          body: { requestId: enrolled.requestId, challenge, proof },
        }),
        422,
        'CHALLENGE_EXPIRED',
      );
    });

    it('refuse une preuve invalide, un défi expiré et une demande inconnue', async () => {
      clock.advance(61_000);
      const enrolled = await enroll();
      const issue = async () =>
        (
          (
            await agent('POST', '/edge/v1/enrollments/challenges', {
              body: { requestId: enrolled.requestId },
            })
          ).body as { challenge: string }
        ).challenge;
      const challenge = await issue();
      const forged = await (
        await TestKey.create()
      ).sign(
        `DTS-ENROLLMENT-RESUME-V1\n${enrolled.requestId}\n${challenge}\n${server.runtime.pki.authorityFingerprint}`,
      );
      expectProblem(
        await agent('POST', '/edge/v1/enrollments/resume', {
          body: { requestId: enrolled.requestId, challenge, proof: forged },
        }),
        422,
        'PROOF_INVALID',
      );
      const late = await issue();
      clock.advance(3 * 60_000);
      const proof = await enrolled.key.sign(
        `DTS-ENROLLMENT-RESUME-V1\n${enrolled.requestId}\n${late}\n${server.runtime.pki.authorityFingerprint}`,
      );
      expectProblem(
        await agent('POST', '/edge/v1/enrollments/resume', {
          body: { requestId: enrolled.requestId, challenge: late, proof },
        }),
        422,
        'CHALLENGE_EXPIRED',
      );
      expectProblem(
        await agent('POST', '/edge/v1/enrollments/challenges', {
          body: { requestId: randomUUID() },
        }),
        404,
        'REQUEST_UNKNOWN',
      );
      clock.advance(61_000);
    });
  });

  describe('opérations de l’agent (mTLS)', () => {
    let enrolled: EnrolledAgent;
    beforeAll(async () => {
      enrolled = await enroll();
    });

    it('exige un certificat client émis par l’autorité locale', async () => {
      expectProblem(await agent('GET', '/edge/v1/agent/policy'), 401, 'IDENTITY_REQUIRED');
      expectProblem(
        await agent('GET', '/edge/v1/agent/policy', {
          identity: await foreignIdentity(enrolled.installationId),
        }),
        401,
        'IDENTITY_INVALID',
      );
    });

    it('signe de vie : présence en ligne, version retenue, révision attendue', async () => {
      const response = await agent('POST', '/edge/v1/agent/contact', {
        identity: enrolled.identity,
        body: {
          sentAt: clock.now().toISOString(),
          agentVersion: '0.4.12',
          policyRevision: 1,
          queueDepth: 3,
        },
      });
      expectContract(response, 200, 'Contact');
      expect((response.body as { policyRevision: number }).policyRevision).toBe(1);
      const list = (await admin('GET', '/admin/v1/installations')).body as {
        installationId: string;
        state: string;
        agentVersion: string;
      }[];
      expect(list.find((item) => item.installationId === enrolled.installationId)).toMatchObject({
        state: 'online',
        agentVersion: '0.4.12',
      });
      clock.advance(91_000);
      const later = (await admin('GET', '/admin/v1/installations')).body as {
        installationId: string;
        state: string;
      }[];
      expect(later.find((item) => item.installationId === enrolled.installationId)?.state).toBe(
        'delayed',
      );
      clock.advance(90_000);
      const offline = (await admin('GET', '/admin/v1/installations')).body as {
        installationId: string;
        state: string;
      }[];
      expect(offline.find((item) => item.installationId === enrolled.installationId)?.state).toBe(
        'offline',
      );
    });

    it('politique : lecture puis résultat d’application', async () => {
      expectContract(
        await agent('GET', '/edge/v1/agent/policy', { identity: enrolled.identity }),
        200,
        'CollectionPolicy',
      );
      const receipt = await agent('POST', '/edge/v1/agent/policy-results', {
        identity: enrolled.identity,
        body: { revision: 1, status: 'applied' },
      });
      expectContract(receipt, 200, 'Receipt');
      expectProblem(
        await agent('POST', '/edge/v1/agent/policy-results', {
          identity: enrolled.identity,
          body: { revision: 99, status: 'applied' },
        }),
        404,
        'POLICY_UNKNOWN',
      );
      const decision = await ownerQuery<{ decision: string }>(
        environment.config,
        'SELECT decision FROM application_politique WHERE installation_id = $1',
        [enrolled.installationId],
      );
      expect(decision).toEqual([{ decision: 'applied' }]);
    });

    it('lots : accepté, doublon, conflit de contenu, séquence réutilisée, lot invalide isolé', async () => {
      const measured = clock.now().toISOString();
      const measurements = (id: string, sequence: string, value: number) => ({
        id,
        sequence,
        schemaVersion: 1,
        payload: {
          kind: 'measurements',
          observations: [
            {
              metric: 'cpu.usage',
              component: 'system',
              measuredAt: measured,
              unit: 'percent',
              quality: 'valid',
              value,
            },
            {
              metric: 'temperature',
              component: 'cpu0',
              measuredAt: measured,
              unit: 'celsius',
              quality: 'unsupported',
            },
          ],
        },
      });
      const first = randomUUID();
      const invalid = randomUUID();
      const send = (batches: unknown[]) =>
        agent('POST', '/edge/v1/agent/batches', { identity: enrolled.identity, body: { batches } });

      const accepted = await send([
        measurements(first, '1', 12.5),
        { ...measurements(invalid, '2', 150) },
      ]);
      expectContract(accepted, 200, 'BatchResult');
      expect((accepted.body as { results: unknown[] }).results).toEqual([
        { id: first, status: 'accepted' },
        { id: invalid, status: 'rejected', code: 'SCHEMA_INVALID' },
      ]);

      const again = await send([
        measurements(first, '1', 12.5),
        measurements(first, '1', 13),
        measurements(randomUUID(), '1', 1),
      ]);
      expectContract(again, 200, 'BatchResult');
      expect(
        (again.body as { results: { status: string; code?: string }[] }).results.map((item) => [
          item.status,
          item.code,
        ]),
      ).toEqual([
        ['duplicate', undefined],
        ['conflict', 'BATCH_CONFLICT'],
        ['conflict', 'SEQUENCE_REUSED'],
      ]);

      const stored = await ownerQuery<{
        indicateur: string;
        valeur: number | null;
        qualite: string;
      }>(
        environment.config,
        `SELECT s.indicateur, o.valeur, o.qualite FROM observation o JOIN serie s ON s.id = o.serie_id
          WHERE s.installation_id = $1 ORDER BY o.rang`,
        [enrolled.installationId],
      );
      expect(stored).toEqual([
        { indicateur: 'cpu.usage', valeur: 12.5, qualite: 'valid' },
        { indicateur: 'temperature', valeur: null, qualite: 'unsupported' },
      ]);
      expectProblem(await send([]), 400, 'REQUEST_INVALID');
    });

    it('inventaire : composants, interfaces, logiciels ; le bien prend le nom d’hôte et le numéro de série', async () => {
      const id = randomUUID();
      const response = await agent('POST', '/edge/v1/agent/batches', {
        identity: enrolled.identity,
        body: {
          batches: [
            {
              id,
              sequence: '10',
              schemaVersion: 1,
              payload: {
                kind: 'inventory',
                snapshot: {
                  observedAt: clock.now().toISOString(),
                  coverage: 'complete',
                  hostName: 'PC-COMPTA-01',
                  items: [
                    {
                      kind: 'system',
                      label: 'Latitude 5440',
                      manufacturer: 'Dell Inc.',
                      serial: 'ABC1234',
                    },
                    {
                      kind: 'cpu',
                      label: 'Intel Core i5-1345U',
                      attributes: { 'cpu.cores': '10' },
                    },
                    {
                      kind: 'disk',
                      label: 'NVMe SSD',
                      capacityBytes: '512110190592',
                      health: 'normal',
                    },
                    { kind: 'disk', label: 'NVMe SSD' },
                    {
                      kind: 'network',
                      label: 'Ethernet',
                      mac: '00-11-22-33-44-55',
                      addresses: ['192.168.1.20'],
                      health: 'normal',
                    },
                    { kind: 'software', label: '7-Zip', version: '24.08' },
                    { kind: 'service', label: 'DtsMonitorAgent' },
                  ],
                },
              },
            },
          ],
        },
      });
      expectContract(response, 200, 'BatchResult');
      expect((response.body as { results: { status: string }[] }).results[0]?.status).toBe(
        'accepted',
      );

      const detail = await admin('GET', `/admin/v1/installations/${enrolled.installationId}`);
      expect(detail.status).toBe(200);
      const body = detail.body as {
        installation: { assetName: string; serialNumber: string };
        inventory: {
          components: { kind: string; attributes: Record<string, string> }[];
          networkInterfaces: unknown[];
          software: unknown[];
        };
        latestMeasurements: { metric: string; value: number | null }[];
      };
      expect(body.installation).toMatchObject({
        assetName: 'PC-COMPTA-01',
        serialNumber: 'ABC1234',
      });
      expect(body.inventory.components).toHaveLength(4);
      expect(body.inventory.components.find((item) => item.kind === 'cpu')?.attributes).toEqual({
        'cpu.cores': '10',
      });
      expect(body.inventory.networkInterfaces).toEqual([
        {
          name: 'Ethernet',
          mac: '00-11-22-33-44-55',
          addresses: ['192.168.1.20'],
          health: 'normal',
        },
      ]);
      expect(body.inventory.software).toEqual([
        { kind: 'service', name: 'DtsMonitorAgent', version: null },
        { kind: 'software', name: '7-Zip', version: '24.08' },
      ]);
      expect(body.latestMeasurements.map((item) => [item.metric, item.value])).toEqual([
        ['cpu.usage', 12.5],
        ['temperature', null],
      ]);
    });

    it('renouvelle le certificat avec une nouvelle clé ; le nouveau certificat est accepté', async () => {
      expectProblem(
        await agent('POST', '/edge/v1/agent/certificate', {
          identity: enrolled.identity,
          body: {
            certificateRequest: await enrolled.key.certificateRequest(enrolled.installationId),
          },
        }),
        422,
        'CSR_INVALID',
      );
      const newKey = await TestKey.create();
      const renewed = await agent('POST', '/edge/v1/agent/certificate', {
        identity: enrolled.identity,
        body: { certificateRequest: await newKey.certificateRequest(enrolled.installationId) },
      });
      expectContract(renewed, 200, 'RenewedCertificate');
      expect(renewed.headers['cache-control']).toBe('no-store');
      const identity = {
        cert: (renewed.body as { certificate: string }).certificate,
        key: newKey.privateKeyPem,
      };
      expectContract(
        await agent('GET', '/edge/v1/agent/policy', { identity }),
        200,
        'CollectionPolicy',
      );
      enrolled = { ...enrolled, identity, key: newKey };
    });

    it('révocation : refus immédiat, y compris sur une connexion déjà ouverte, et reprise refusée', async () => {
      const keepAlive = new Agent({ keepAlive: true, maxSockets: 1 });
      try {
        expectContract(
          await agent('GET', '/edge/v1/agent/policy', {
            identity: enrolled.identity,
            agent: keepAlive,
          }),
          200,
          'CollectionPolicy',
        );
        const revoked = await admin(
          'POST',
          `/admin/v1/installations/${enrolled.installationId}/revocations`,
          { reason: 'Poste volé' },
        );
        expect(revoked.status).toBe(200);
        expectProblem(
          await agent('GET', '/edge/v1/agent/policy', {
            identity: enrolled.identity,
            agent: keepAlive,
          }),
          401,
          'AGENT_REVOKED',
        );
      } finally {
        keepAlive.destroy();
      }
      expect(
        (
          await admin('POST', `/admin/v1/installations/${enrolled.installationId}/revocations`, {
            reason: 'Deuxième fois',
          })
        ).status,
      ).toBe(200);
      const challenge = (
        (
          await agent('POST', '/edge/v1/enrollments/challenges', {
            body: { requestId: enrolled.requestId },
          })
        ).body as { challenge: string }
      ).challenge;
      const firstKeyProof = await enrolled.key.sign(
        `DTS-ENROLLMENT-RESUME-V1\n${enrolled.requestId}\n${challenge}\n${server.runtime.pki.authorityFingerprint}`,
      );
      // La clé courante n'est plus celle de la demande (renouvelée) : la preuve est refusée avant même la révocation.
      expectProblem(
        await agent('POST', '/edge/v1/enrollments/resume', {
          body: { requestId: enrolled.requestId, challenge, proof: firstKeyProof },
        }),
        422,
        'PROOF_INVALID',
      );
      const list = (await admin('GET', '/admin/v1/installations')).body as {
        installationId: string;
        state: string;
      }[];
      expect(list.find((item) => item.installationId === enrolled.installationId)?.state).toBe(
        'revoked',
      );
      const revokedCertificates = await ownerQuery<{ count: string }>(
        environment.config,
        'SELECT count(*) AS count FROM certificat WHERE installation_id = $1 AND revoque_le IS NULL',
        [enrolled.installationId],
      );
      expect(revokedCertificates[0]?.count).toBe('0');
      expectProblem(
        await admin('POST', `/admin/v1/installations/${randomUUID()}/revocations`, { reason: 'x' }),
        404,
        'INSTALLATION_UNKNOWN',
      );
    });

    it('révocation : la reprise avec la clé de la demande renvoie AGENT_REVOKED', async () => {
      clock.advance(61_000);
      const other = await enroll();
      await admin('POST', `/admin/v1/installations/${other.installationId}/revocations`, {
        reason: 'Test',
      });
      const challenge = (
        (
          await agent('POST', '/edge/v1/enrollments/challenges', {
            body: { requestId: other.requestId },
          })
        ).body as { challenge: string }
      ).challenge;
      const proof = await other.key.sign(
        `DTS-ENROLLMENT-RESUME-V1\n${other.requestId}\n${challenge}\n${server.runtime.pki.authorityFingerprint}`,
      );
      expectProblem(
        await agent('POST', '/edge/v1/enrollments/resume', {
          body: { requestId: other.requestId, challenge, proof },
        }),
        401,
        'AGENT_REVOKED',
      );
      expectProblem(
        await agent('POST', '/edge/v1/agent/contact', {
          identity: other.identity,
          body: {
            sentAt: clock.now().toISOString(),
            agentVersion: '0.4.11',
            policyRevision: 1,
            queueDepth: 0,
          },
        }),
        401,
        'AGENT_REVOKED',
      );
    });
  });
});

describe.skipIf(!databaseConfigured)('redémarrage et migrations', () => {
  it('redémarre sur la même base sans rien recréer', async () => {
    const environment = createTestEnvironment();
    try {
      const options = { serverNames: TEST_SERVER_NAMES, logger: false as const };
      const first = await startEdgeServer(environment.config, options);
      const context = first.runtime.context;
      const fingerprint = first.runtime.pki.authorityFingerprint;
      const token = first.runtime.adminToken;
      await first.close();
      const second = await startEdgeServer(environment.config, options);
      try {
        expect(second.migrations.applied).toEqual([]);
        expect(second.runtime.context).toEqual(context);
        expect(second.runtime.pki.authorityFingerprint).toBe(fingerprint);
        expect(second.runtime.adminToken).toBe(token);
      } finally {
        await second.close();
      }
    } finally {
      await environment.dispose();
    }
  }, 60_000);

  it('refuse de démarrer si une migration appliquée a été modifiée ou si la numérotation est discontinue', async () => {
    const environment = createTestEnvironment();
    const directory = mkdtempSync(join(tmpdir(), 'dts-edge-migrations-'));
    try {
      cpSync(defaultMigrationsDirectory(), directory, { recursive: true });
      await migrate(environment.config.database, directory);
      writeFileSync(join(directory, '0001_serveur_minimal.sql'), '-- modifiée\n', { flag: 'a' });
      await expect(migrate(environment.config.database, directory)).rejects.toThrow(
        /modifiée après son application/,
      );
      writeFileSync(join(directory, '0009_trou.sql'), 'SELECT 1;');
      expect(() => readMigrations(directory)).toThrow(MigrationError);
    } finally {
      rmSync(directory, { recursive: true, force: true });
      await environment.dispose();
    }
  }, 60_000);
});
