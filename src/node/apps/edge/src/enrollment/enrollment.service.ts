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
import { type RefusalReason, recordRefusal } from '../parc/refusals';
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
  org_id: string;
  id: string;
  empreinte_cle: Buffer;
  cle_publique: Buffer;
  installation_id: string;
  installation_statut: string;
}

/** Invitation consommée : organisation, groupe visé et poste existant éventuel (ADR 0016, O9). */
interface ConsumedInvitation {
  org_id: string;
  id: string;
  groupe_id: string;
  bien_cible: string | null;
}

/**
 * Enrôlement des agents (contrat 0.4.0) : code à usage unique consommé atomiquement avec la création (ou la reprise,
 * O9) du bien, de l'installation et du certificat ; requête rejouée → même réponse ; reprise par défi et preuve de
 * possession. L'organisation est celle du code (ADR 0016, O1). Les échecs sont limités à 5 par minute et par adresse,
 * journalisés sans le code ni la preuve, et inscrits au journal des agents inconnus.
 */
@Injectable()
export class EnrollmentService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async enroll(body: EnrollmentRequestBody, caller: CallerInfo): Promise<EnrollmentBody> {
    await this.ensureNotThrottled(caller);
    const { database, context, pki, clock } = this.runtime;
    const verified = await pki.verifyCertificateRequest(body.certificateRequest);

    const existing = await this.findDemand(database, body.requestId);
    if (existing !== undefined) {
      return this.replay(existing, verified.keyDigest, body.requestId);
    }

    const normalized = normalizeInvitationCode(body.invitationCode);
    if (normalized === null) {
      await this.refuse(caller, 'enrolement refuse', 'code invalide', 'codeUnknown');
      throw Problems.invitationInvalid();
    }
    const digest = invitationDigest(normalized);

    const now = clock.now();
    try {
      return await database.transaction(async (client) => {
        const invitation = (
          await client.query<ConsumedInvitation>(
            `UPDATE invitation SET consommee_le = $2
              WHERE empreinte = $1 AND consommee_le IS NULL AND expire_le > $2
                AND org_id IN (SELECT id FROM organisation WHERE statut = 'active')
              RETURNING org_id, id, groupe_id, bien_cible`,
            [digest, now],
          )
        ).rows[0];
        if (invitation === undefined) {
          throw Problems.invitationInvalid();
        }
        const organizationId = invitation.org_id;
        const reused = await client.query('SELECT 1 FROM demande WHERE empreinte_cle = $1', [
          verified.keyDigest,
        ]);
        if ((reused.rowCount ?? 0) > 0) {
          throw Problems.conflict('KEY_REUSED', 'Cette clé a déjà servi à un enrôlement.');
        }

        const installationId = randomUUID();
        const target = await this.prepareAsset(client, invitation, now);
        await client.query(
          `INSERT INTO demande (org_id, id, invitation_id, empreinte_cle, cree_le, statut, cle_publique)
           VALUES ($1, $2, $3, $4, $5, 'completed', $6)`,
          [organizationId, body.requestId, invitation.id, verified.keyDigest, now, verified.spki],
        );
        await client.query(
          `INSERT INTO installation (org_id, id, bien_id, demande_id, serveur_id, version, statut, installe_le)
           VALUES ($1, $2, $3, $4, $5, $6, 'active', $7)`,
          [
            organizationId,
            installationId,
            target.assetId,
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
            organizationId,
            randomUUID(),
            installationId,
            certificate.fingerprint,
            certificate.notBefore,
            certificate.notAfter,
            certificate.pem,
          ],
        );
        const policy = await readActivePolicy(client, organizationId);
        await client.query(
          `INSERT INTO application_politique (org_id, installation_id, politique_id, decision)
           VALUES ($1, $2, $3, 'proposed')`,
          [organizationId, installationId, policy.id],
        );
        await client.query(
          `INSERT INTO presence (org_id, installation_id, derniere_vie, etat, seuil_secondes)
           VALUES ($1, $2, NULL, 'unknown', $3)`,
          [organizationId, installationId, presenceThresholdSeconds(policy)],
        );
        await audit(client, {
          at: now,
          category: 'enrolement',
          action: target.reenrolled ? 'reenrolement accepte' : 'enrolement accepte',
          result: `installation ${installationId}, bien ${target.assetNumber}, groupe ${invitation.groupe_id}`,
          author: installationId,
          correlation: caller.traceId,
        });
        return {
          requestId: body.requestId,
          installationId,
          organizationId,
          edgeId: context.serverId,
          assetId: target.assetId,
          assetNumber: target.assetNumber,
          certificate: certificate.chainPem,
          policy: toCollectionPolicy(policy),
        };
      });
    } catch (error) {
      if (error instanceof ProblemException && error.code === 'INVITATION_INVALID') {
        const reason = await this.invitationFailure(digest, now);
        await this.refuse(
          caller,
          'enrolement refuse',
          'code inconnu, expire ou deja utilise',
          reason,
        );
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
    await this.ensureNotThrottled(caller);
    const { database, clock } = this.runtime;
    const demand = await this.findDemand(database, requestId);
    if (demand === undefined) {
      await this.refuse(caller, 'defi refuse', 'demande inconnue', 'invalidRequest');
      throw Problems.requestUnknown();
    }
    const now = clock.now();
    const open = await database.query<{ count: string }>(
      `SELECT count(*) AS count FROM defi
        WHERE org_id = $1 AND demande_id = $2 AND consomme_le IS NULL AND expire_le > $3`,
      [demand.org_id, requestId, now],
    );
    if (Number(open.rows[0]?.count ?? 0) >= MAX_OPEN_CHALLENGES) {
      throw Problems.tooManyRequests(Math.ceil(CHALLENGE_LIFETIME_MS / 1000));
    }
    await database.query(
      `DELETE FROM defi WHERE org_id = $1 AND demande_id = $2 AND expire_le < $3`,
      [demand.org_id, requestId, new Date(now.getTime() - 86_400_000)],
    );
    const challenge = randomBytes(32).toString('base64url');
    const expiresAt = new Date(now.getTime() + CHALLENGE_LIFETIME_MS);
    await database.query(
      `INSERT INTO defi (org_id, id, demande_id, empreinte_defi, expire_le) VALUES ($1, $2, $3, $4, $5)`,
      [demand.org_id, randomUUID(), requestId, sha256(challenge), expiresAt],
    );
    return { requestId, challenge, expiresAt: toContractDate(expiresAt) };
  }

  async resume(body: ResumeRequestBody, caller: CallerInfo): Promise<EnrollmentBody> {
    await this.ensureNotThrottled(caller);
    const { database, clock } = this.runtime;
    const demand = await this.findDemand(database, body.requestId);
    if (demand === undefined) {
      await this.refuse(caller, 'reprise refusee', 'demande inconnue', 'invalidRequest');
      throw Problems.requestUnknown();
    }
    const now = clock.now();
    const consumed = await database.query(
      `UPDATE defi SET consomme_le = $4
        WHERE org_id = $1 AND demande_id = $2 AND empreinte_defi = $3 AND consomme_le IS NULL AND expire_le > $4
        RETURNING id`,
      [demand.org_id, body.requestId, sha256(body.challenge), now],
    );
    if ((consumed.rowCount ?? 0) === 0) {
      await this.refuse(caller, 'reprise refusee', 'defi expire ou deja utilise', 'invalidRequest');
      throw Problems.challengeExpired();
    }
    const proof = Buffer.from(body.proof, 'base64url');
    const valid =
      proof.length === 64 &&
      this.proofMatches(demand.cle_publique, body.requestId, body.challenge, proof);
    if (!valid) {
      await this.refuse(caller, 'reprise refusee', 'preuve invalide', 'invalidRequest');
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
    return this.buildResponse(body.requestId, demand.org_id, demand.installation_id);
  }

  /**
   * Bien de l'installation : poste existant visé par le code (installation précédente révoquée ou absente, numéro,
   * affectation et historique conservés) ou nouveau poste numéroté avec le préfixe du site du groupe, affecté à ce
   * groupe. Le nom d'usage prend provisoirement le numéro, puis le nom Windows au premier inventaire.
   */
  private async prepareAsset(
    client: Queryable,
    invitation: ConsumedInvitation,
    now: Date,
  ): Promise<{ assetId: string; assetNumber: string; reenrolled: boolean }> {
    const organizationId = invitation.org_id;
    if (invitation.bien_cible !== null) {
      const asset = (
        await client.query<{ numero: string; cycle: string }>(
          'SELECT numero, cycle FROM bien WHERE org_id = $1 AND id = $2 FOR UPDATE',
          [organizationId, invitation.bien_cible],
        )
      ).rows[0];
      if (asset === undefined || asset.cycle === 'retired') {
        throw Problems.conflict('ASSET_RETIRED', 'Le poste visé par ce code est réformé.');
      }
      const active = await client.query(
        "SELECT 1 FROM installation WHERE org_id = $1 AND bien_id = $2 AND statut = 'active'",
        [organizationId, invitation.bien_cible],
      );
      if ((active.rowCount ?? 0) > 0) {
        throw Problems.conflict(
          'ASSET_ALREADY_ENROLLED',
          'Le poste visé a déjà un agent actif : révoquez-le avant de réenrôler.',
        );
      }
      const open = await client.query(
        'SELECT 1 FROM affectation WHERE org_id = $1 AND bien_id = $2 AND fin IS NULL',
        [organizationId, invitation.bien_cible],
      );
      if ((open.rowCount ?? 0) === 0) {
        await client.query(
          `INSERT INTO affectation (org_id, id, bien_id, groupe_id, debut, auteur, motif)
           VALUES ($1, $2, $3, $4, $5, 'server', 'Réenrôlement')`,
          [organizationId, randomUUID(), invitation.bien_cible, invitation.groupe_id, now],
        );
      }
      await client.query(
        `INSERT INTO evenement_bien (org_id, id, bien_id, date_action, nature, detail, auteur)
         VALUES ($1, $2, $3, $4, 'reenrolled', '{}'::jsonb, 'server')`,
        [organizationId, randomUUID(), invitation.bien_cible, now],
      );
      return { assetId: invitation.bien_cible, assetNumber: asset.numero, reenrolled: true };
    }

    const site = (
      await client.query<{ site_id: string; prefixe: string }>(
        `SELECT s.id AS site_id, s.prefixe
           FROM groupe g JOIN site s ON s.org_id = g.org_id AND s.id = g.site_id
          WHERE g.org_id = $1 AND g.id = $2`,
        [organizationId, invitation.groupe_id],
      )
    ).rows[0];
    if (site === undefined) {
      throw new Error(`Groupe ${invitation.groupe_id} sans site.`);
    }
    const assetId = randomUUID();
    const assetNumber = await nextAssetNumber(client, organizationId, site.site_id, site.prefixe);
    await client.query(
      "INSERT INTO bien (org_id, id, numero, nom, statut) VALUES ($1, $2, $3, $3, 'active')",
      [organizationId, assetId, assetNumber],
    );
    await client.query(
      `INSERT INTO affectation (org_id, id, bien_id, groupe_id, debut, auteur, motif)
       VALUES ($1, $2, $3, $4, $5, 'server', 'Enrôlement')`,
      [organizationId, randomUUID(), assetId, invitation.groupe_id, now],
    );
    await client.query(
      `INSERT INTO evenement_bien (org_id, id, bien_id, date_action, nature, detail, auteur)
       VALUES ($1, $2, $3, $4, 'registered', $5, 'server')`,
      [organizationId, randomUUID(), assetId, now, JSON.stringify({ to: assetNumber })],
    );
    return { assetId, assetNumber, reenrolled: false };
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
    return this.buildResponse(requestId, demand.org_id, demand.installation_id);
  }

  private async buildResponse(
    requestId: string,
    organizationId: string,
    installationId: string,
  ): Promise<EnrollmentBody> {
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
        [organizationId, installationId],
      )
    ).rows[0];
    if (row === undefined) {
      throw new Error(`Installation ${installationId} incomplète.`);
    }
    const policy = await readActivePolicy(database, organizationId);
    return {
      requestId,
      installationId,
      organizationId,
      edgeId: context.serverId,
      assetId: row.bien_id,
      assetNumber: row.numero,
      certificate: pki.chainOf(row.pem),
      policy: toCollectionPolicy(policy),
    };
  }

  private async findDemand(client: Queryable, requestId: string): Promise<DemandRow | undefined> {
    const result = await client.query<DemandRow>(
      `SELECT d.org_id, d.id, d.empreinte_cle, d.cle_publique, i.id AS installation_id,
              i.statut AS installation_statut
         FROM demande d
         JOIN installation i ON i.org_id = d.org_id AND i.demande_id = d.id
        WHERE d.id = $1`,
      [requestId],
    );
    return result.rows[0];
  }

  /** Motif précis d'un code refusé, pour le journal des agents inconnus (le code lui-même n'est jamais gardé). */
  private async invitationFailure(digest: Buffer, now: Date): Promise<RefusalReason> {
    const row = (
      await this.runtime.database.query<{ consommee_le: Date | null; expire_le: Date }>(
        'SELECT consommee_le, expire_le FROM invitation WHERE empreinte = $1 LIMIT 1',
        [digest],
      )
    ).rows[0];
    if (row === undefined) {
      return 'codeUnknown';
    }
    if (row.consommee_le !== null) {
      return 'codeUsed';
    }
    return row.expire_le.getTime() <= now.getTime() ? 'codeExpired' : 'codeUnknown';
  }

  private async ensureNotThrottled(caller: CallerInfo): Promise<void> {
    const wait = this.runtime.enrollmentFailures.retryAfterSeconds(
      caller.address,
      this.runtime.clock.now().getTime(),
    );
    if (wait > 0) {
      await recordRefusal(this.runtime, {
        kind: 'enrollment',
        reason: 'tooManyAttempts',
        address: caller.address,
      }).catch(() => undefined);
      throw Problems.tooManyRequests(wait);
    }
  }

  private async refuse(
    caller: CallerInfo,
    action: string,
    reason: string,
    refusal: RefusalReason,
  ): Promise<void> {
    const now = this.runtime.clock.now();
    this.runtime.enrollmentFailures.recordFailure(caller.address, now.getTime());
    await audit(this.runtime.database, {
      at: now,
      category: 'enrolement',
      action,
      result: `${reason} (adresse ${caller.address})`,
      correlation: caller.traceId,
    });
    await recordRefusal(this.runtime, {
      kind: 'enrollment',
      reason: refusal,
      address: caller.address,
    }).catch(() => undefined);
  }
}

/**
 * Numéro de parc suivant d'un site : préfixe + « -PC- » + séquence sur 4 chiffres au moins (E5-7). Le site est
 * verrouillé pendant le calcul ; un numéro n'est jamais réutilisé (O2) : la séquence part du plus grand numéro émis.
 */
export async function nextAssetNumber(
  client: Queryable,
  organizationId: string,
  siteId: string,
  prefix: string,
): Promise<string> {
  await client.query('SELECT 1 FROM site WHERE org_id = $1 AND id = $2 FOR UPDATE', [
    organizationId,
    siteId,
  ]);
  const result = await client.query<{ last: string }>(
    `SELECT coalesce(max((regexp_match(numero, '^' || $2 || '-PC-([0-9]{1,12})$'))[1]::bigint), 0) AS last
       FROM bien WHERE org_id = $1`,
    [organizationId, prefix],
  );
  const next = Number(result.rows[0]?.last ?? 0) + 1;
  return `${prefix}-PC-${String(next).padStart(4, '0')}`;
}

/** Version de l'agent lue dans l'en-tête User-Agent (« DtsMonitor-Agent/0.4.11 »). */
export function agentVersionOf(userAgent: string | undefined): string {
  const match = /^DtsMonitor-Agent\/([0-9A-Za-z.+-]{1,30})(?:\s|$)/.exec(userAgent ?? '');
  return match?.[1] ?? 'inconnue';
}

function sha256(text: string): Buffer {
  return createHash('sha256').update(text, 'utf8').digest();
}
