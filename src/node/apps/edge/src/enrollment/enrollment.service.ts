import { createHash, randomBytes, randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import {
  readActivePolicy,
  toCollectionPolicy,
  type CollectionPolicyBody,
  presenceThresholdSeconds,
} from '../agent/policy';
import { audit } from '../audit/audit';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import { SqlState, hasSqlState, type Queryable } from '../database/database';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import { invitationDigest, normalizeInvitationCode } from './invitation-code';

/** Durée de validité d'un défi de reprise (contrat : 2 minutes au plus). */
export const CHALLENGE_LIFETIME_MS = 2 * 60_000;
/** Nombre maximal de défis en cours pour une même demande. */
export const MAX_OPEN_CHALLENGES = 5;

/** Contexte réseau d'une requête d'enrôlement. */
export interface CallerInfo {
  readonly address: string;
  readonly userAgent: string | undefined;
  readonly traceId: string;
}

/** Réponse Enrollment du contrat. */
export interface EnrollmentBody {
  requestId: string;
  installationId: string;
  organizationId: string;
  edgeId: string;
  assetId: string;
  assetNumber: string;
  certificate: string;
  policy: CollectionPolicyBody;
}

interface EnrollmentRequestBody {
  requestId: string;
  invitationCode: string;
  certificateRequest: string;
}

interface ResumeRequestBody {
  requestId: string;
  challenge: string;
  proof: string;
}

interface DemandRow {
  id: string;
  empreinte_cle: Buffer;
  cle_publique: Buffer;
  installation_id: string;
  installation_statut: string;
}

/**
 * Enrôlement des agents (contrat 0.4.0) : code à usage unique consommé atomiquement avec la création du bien, de
 * l'installation et du certificat ; requête rejouée → même réponse ; reprise par défi et preuve de possession.
 * Les échecs sont limités à 5 par minute et par adresse, et journalisés sans le code ni la preuve.
 */
@Injectable()
export class EnrollmentService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async enroll(body: EnrollmentRequestBody, caller: CallerInfo): Promise<EnrollmentBody> {
    this.ensureNotThrottled(caller);
    const { database, context, pki, clock } = this.runtime;
    const verified = await pki.verifyCertificateRequest(body.certificateRequest);

    const existing = await this.findDemand(database, body.requestId);
    if (existing !== undefined) {
      return this.replay(existing, verified.keyDigest, body.requestId);
    }

    const normalized = normalizeInvitationCode(body.invitationCode);
    if (normalized === null) {
      await this.refuse(caller, 'enrolement refuse', 'code invalide');
      throw Problems.invitationInvalid();
    }

    const now = clock.now();
    try {
      return await database.transaction(async (client) => {
        const invitation = (
          await client.query<{ id: string; groupe_id: string }>(
            `UPDATE invitation SET consommee_le = $3
              WHERE org_id = $1 AND empreinte = $2 AND consommee_le IS NULL AND expire_le > $3
              RETURNING id, groupe_id`,
            [context.organizationId, invitationDigest(normalized), now],
          )
        ).rows[0];
        if (invitation === undefined) {
          throw Problems.invitationInvalid();
        }
        const reused = await client.query(
          'SELECT 1 FROM demande WHERE org_id = $1 AND empreinte_cle = $2',
          [context.organizationId, verified.keyDigest],
        );
        if ((reused.rowCount ?? 0) > 0) {
          throw Problems.conflict('KEY_REUSED', 'Cette clé a déjà servi à un enrôlement.');
        }

        const assetId = randomUUID();
        const installationId = randomUUID();
        const assetNumber = await this.nextAssetNumber(client);
        await client.query(
          "INSERT INTO bien (org_id, id, numero, nom, statut) VALUES ($1, $2, $3, $3, 'active')",
          [context.organizationId, assetId, assetNumber],
        );
        await client.query(
          `INSERT INTO demande (org_id, id, invitation_id, empreinte_cle, cree_le, statut, cle_publique)
           VALUES ($1, $2, $3, $4, $5, 'completed', $6)`,
          [
            context.organizationId,
            body.requestId,
            invitation.id,
            verified.keyDigest,
            now,
            verified.spki,
          ],
        );
        await client.query(
          `INSERT INTO installation (org_id, id, bien_id, demande_id, serveur_id, version, statut, installe_le)
           VALUES ($1, $2, $3, $4, $5, $6, 'active', $7)`,
          [
            context.organizationId,
            installationId,
            assetId,
            body.requestId,
            context.serverId,
            agentVersionOf(caller.userAgent),
            now,
          ],
        );
        const certificate = await pki.issueAgentCertificate(verified.spki, installationId);
        await client.query(
          `INSERT INTO certificat (org_id, id, installation_id, empreinte, debut, expiration, pem)
           VALUES ($1, $2, $3, $4, $5, $6, $7)`,
          [
            context.organizationId,
            randomUUID(),
            installationId,
            certificate.fingerprint,
            certificate.notBefore,
            certificate.notAfter,
            certificate.pem,
          ],
        );
        const policy = await readActivePolicy(client, context);
        await client.query(
          `INSERT INTO application_politique (org_id, installation_id, politique_id, decision)
           VALUES ($1, $2, $3, 'proposed')`,
          [context.organizationId, installationId, policy.id],
        );
        await client.query(
          `INSERT INTO presence (org_id, installation_id, derniere_vie, etat, seuil_secondes)
           VALUES ($1, $2, NULL, 'unknown', $3)`,
          [context.organizationId, installationId, presenceThresholdSeconds(policy)],
        );
        await audit(client, {
          at: now,
          category: 'enrolement',
          action: 'enrolement accepte',
          result: `installation ${installationId}, bien ${assetNumber}, groupe ${invitation.groupe_id}`,
          author: installationId,
          correlation: caller.traceId,
        });
        return {
          requestId: body.requestId,
          installationId,
          organizationId: context.organizationId,
          edgeId: context.serverId,
          assetId,
          assetNumber,
          certificate: certificate.chainPem,
          policy: toCollectionPolicy(policy),
        };
      });
    } catch (error) {
      if (error instanceof ProblemException && error.code === 'INVITATION_INVALID') {
        await this.refuse(caller, 'enrolement refuse', 'code inconnu, expire ou deja utilise');
        throw error;
      }
      if (hasSqlState(error, SqlState.uniqueViolation)) {
        // Même requestId traité en parallèle : la première transaction a gagné, on renvoie sa réponse.
        const winner = await this.findDemand(database, body.requestId);
        if (winner !== undefined) {
          return this.replay(winner, verified.keyDigest, body.requestId);
        }
      }
      throw error;
    }
  }

  async issueChallenge(
    requestId: string,
    caller: CallerInfo,
  ): Promise<{ requestId: string; challenge: string; expiresAt: string }> {
    this.ensureNotThrottled(caller);
    const { database, context, clock } = this.runtime;
    const demand = await this.findDemand(database, requestId);
    if (demand === undefined) {
      await this.refuse(caller, 'defi refuse', 'demande inconnue');
      throw Problems.requestUnknown();
    }
    const now = clock.now();
    const open = await database.query<{ count: string }>(
      `SELECT count(*) AS count FROM defi
        WHERE org_id = $1 AND demande_id = $2 AND consomme_le IS NULL AND expire_le > $3`,
      [context.organizationId, requestId, now],
    );
    if (Number(open.rows[0]?.count ?? 0) >= MAX_OPEN_CHALLENGES) {
      throw Problems.tooManyRequests(Math.ceil(CHALLENGE_LIFETIME_MS / 1000));
    }
    await database.query(
      `DELETE FROM defi WHERE org_id = $1 AND demande_id = $2 AND expire_le < $3`,
      [context.organizationId, requestId, new Date(now.getTime() - 86_400_000)],
    );
    const challenge = randomBytes(32).toString('base64url');
    const expiresAt = new Date(now.getTime() + CHALLENGE_LIFETIME_MS);
    await database.query(
      `INSERT INTO defi (org_id, id, demande_id, empreinte_defi, expire_le) VALUES ($1, $2, $3, $4, $5)`,
      [context.organizationId, randomUUID(), requestId, sha256(challenge), expiresAt],
    );
    return { requestId, challenge, expiresAt: toContractDate(expiresAt) };
  }

  async resume(body: ResumeRequestBody, caller: CallerInfo): Promise<EnrollmentBody> {
    this.ensureNotThrottled(caller);
    const { database, context, clock } = this.runtime;
    const demand = await this.findDemand(database, body.requestId);
    if (demand === undefined) {
      await this.refuse(caller, 'reprise refusee', 'demande inconnue');
      throw Problems.requestUnknown();
    }
    const now = clock.now();
    const consumed = await database.query(
      `UPDATE defi SET consomme_le = $4
        WHERE org_id = $1 AND demande_id = $2 AND empreinte_defi = $3 AND consomme_le IS NULL AND expire_le > $4
        RETURNING id`,
      [context.organizationId, body.requestId, sha256(body.challenge), now],
    );
    if ((consumed.rowCount ?? 0) === 0) {
      await this.refuse(caller, 'reprise refusee', 'defi expire ou deja utilise');
      throw Problems.challengeExpired();
    }
    const proof = Buffer.from(body.proof, 'base64url');
    const valid =
      proof.length === 64 &&
      this.proofMatches(demand.cle_publique, body.requestId, body.challenge, proof);
    if (!valid) {
      await this.refuse(caller, 'reprise refusee', 'preuve invalide');
      throw Problems.proofInvalid();
    }
    if (demand.installation_statut !== 'active') {
      throw Problems.agentRevoked();
    }
    await audit(database, {
      at: now,
      category: 'enrolement',
      action: 'reprise acceptee',
      result: `installation ${demand.installation_id}`,
      author: demand.installation_id,
      correlation: caller.traceId,
    });
    return this.buildResponse(body.requestId, demand.installation_id);
  }

  private proofMatches(spki: Buffer, requestId: string, challenge: string, proof: Buffer): boolean {
    try {
      return this.runtime.pki.verifyResumeProof(spki, requestId, challenge, proof);
    } catch {
      return false;
    }
  }

  private async replay(
    demand: DemandRow,
    keyDigest: Buffer,
    requestId: string,
  ): Promise<EnrollmentBody> {
    if (!demand.empreinte_cle.equals(keyDigest)) {
      throw Problems.conflict(
        'REQUEST_CONFLICT',
        'Cette demande a été enregistrée avec une autre clé.',
      );
    }
    if (demand.installation_statut !== 'active') {
      throw Problems.agentRevoked();
    }
    return this.buildResponse(requestId, demand.installation_id);
  }

  private async buildResponse(requestId: string, installationId: string): Promise<EnrollmentBody> {
    const { database, context, pki } = this.runtime;
    const row = (
      await database.query<{ bien_id: string; numero: string; pem: string }>(
        `SELECT i.bien_id, b.numero, c.pem
           FROM installation i
           JOIN bien b ON b.org_id = i.org_id AND b.id = i.bien_id
           JOIN LATERAL (
             SELECT pem FROM certificat
              WHERE org_id = i.org_id AND installation_id = i.id
              ORDER BY debut, id LIMIT 1
           ) c ON true
          WHERE i.org_id = $1 AND i.id = $2`,
        [context.organizationId, installationId],
      )
    ).rows[0];
    if (row === undefined) {
      throw new Error(`Installation ${installationId} incomplète.`);
    }
    const policy = await readActivePolicy(database, context);
    return {
      requestId,
      installationId,
      organizationId: context.organizationId,
      edgeId: context.serverId,
      assetId: row.bien_id,
      assetNumber: row.numero,
      certificate: pki.chainOf(row.pem),
      policy: toCollectionPolicy(policy),
    };
  }

  private async findDemand(client: Queryable, requestId: string): Promise<DemandRow | undefined> {
    const result = await client.query<DemandRow>(
      `SELECT d.id, d.empreinte_cle, d.cle_publique, i.id AS installation_id, i.statut AS installation_statut
         FROM demande d
         JOIN installation i ON i.org_id = d.org_id AND i.demande_id = d.id
        WHERE d.org_id = $1 AND d.id = $2`,
      [this.runtime.context.organizationId, requestId],
    );
    return result.rows[0];
  }

  /** Numéro de parc suivant du site : préfixe + « -PC- » + séquence sur 4 chiffres au moins (E5-7). */
  private async nextAssetNumber(client: Queryable): Promise<string> {
    const { context } = this.runtime;
    await client.query('SELECT 1 FROM site WHERE org_id = $1 AND id = $2 FOR UPDATE', [
      context.organizationId,
      context.siteId,
    ]);
    const result = await client.query<{ last: string }>(
      `SELECT coalesce(max((regexp_match(numero, '^' || $2 || '-PC-([0-9]{1,12})$'))[1]::bigint), 0) AS last
         FROM bien WHERE org_id = $1`,
      [context.organizationId, context.sitePrefix],
    );
    const next = Number(result.rows[0]?.last ?? 0) + 1;
    return `${context.sitePrefix}-PC-${String(next).padStart(4, '0')}`;
  }

  private ensureNotThrottled(caller: CallerInfo): void {
    const wait = this.runtime.enrollmentFailures.retryAfterSeconds(
      caller.address,
      this.runtime.clock.now().getTime(),
    );
    if (wait > 0) {
      throw Problems.tooManyRequests(wait);
    }
  }

  private async refuse(caller: CallerInfo, action: string, reason: string): Promise<void> {
    const now = this.runtime.clock.now();
    this.runtime.enrollmentFailures.recordFailure(caller.address, now.getTime());
    await audit(this.runtime.database, {
      at: now,
      category: 'enrolement',
      action,
      result: `${reason} (adresse ${caller.address})`,
      correlation: caller.traceId,
    });
  }
}

/** Version de l'agent lue dans l'en-tête User-Agent (« PcSentinel-Agent/0.4.11 »). */
export function agentVersionOf(userAgent: string | undefined): string {
  const match = /^PcSentinel-Agent\/([0-9A-Za-z.+-]{1,30})(?:\s|$)/.exec(userAgent ?? '');
  return match?.[1] ?? 'inconnue';
}

function sha256(text: string): Buffer {
  return createHash('sha256').update(text, 'utf8').digest();
}
