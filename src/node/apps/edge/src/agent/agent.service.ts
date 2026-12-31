import { randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { audit } from '../audit/audit';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import { agentVersionOf } from '../enrollment/enrollment.service';
import { type AgentIdentity, EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import {
  type CollectionPolicyBody,
  presenceThresholdSeconds,
  readActivePolicy,
  toCollectionPolicy,
} from './policy';

/** Renouvellements permis par installation sur 24 heures (protection contre une boucle de l'agent). */
export const MAX_RENEWALS_PER_DAY = 5;

/** Opérations de l'agent authentifié : signe de vie, politique, résultat d'application, renouvellement. */
@Injectable()
export class AgentService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  /**
   * Signe de vie : présence mise à jour, version de l'agent retenue, révision de politique attendue renvoyée. Une
   * annonce de veille ou d'arrêt (`powerEvent`, ADR 0014 P2) est datée ; elle est effacée par le signe de vie suivant.
   */
  async recordContact(
    agent: AgentIdentity,
    heartbeat: { agentVersion: string; powerEvent?: 'suspend' | 'shutdown' },
  ): Promise<{ receivedAt: string; policyRevision: number }> {
    const { database, clock } = this.runtime;
    const now = clock.now();
    const policy = await readActivePolicy(database, agent.organizationId);
    const announcement = heartbeat.powerEvent ?? null;
    await database.query(
      `INSERT INTO presence (org_id, installation_id, derniere_vie, etat, seuil_secondes, annonce, annonce_le)
       VALUES ($1, $2, $3, 'online', $4, $5::text, CASE WHEN $5::text IS NULL THEN NULL ELSE $3::timestamptz END)
       ON CONFLICT (org_id, installation_id)
       DO UPDATE SET derniere_vie = EXCLUDED.derniere_vie, etat = 'online', seuil_secondes = EXCLUDED.seuil_secondes,
                     annonce = EXCLUDED.annonce, annonce_le = EXCLUDED.annonce_le`,
      [
        agent.organizationId,
        agent.installationId,
        now,
        presenceThresholdSeconds(policy),
        announcement,
      ],
    );
    await database.query(
      'UPDATE installation SET version = $3 WHERE org_id = $1 AND id = $2 AND version IS DISTINCT FROM $3',
      [agent.organizationId, agent.installationId, heartbeat.agentVersion],
    );
    return { receivedAt: toContractDate(now), policyRevision: policy.revision };
  }

  /** Politique en vigueur ; l'envoi est noté « proposée » jusqu'au résultat de l'agent. */
  async readPolicy(agent: AgentIdentity): Promise<CollectionPolicyBody> {
    const { database } = this.runtime;
    const policy = await readActivePolicy(database, agent.organizationId);
    await database.query(
      `INSERT INTO application_politique (org_id, installation_id, politique_id, decision)
       VALUES ($1, $2, $3, 'proposed') ON CONFLICT DO NOTHING`,
      [agent.organizationId, agent.installationId, policy.id],
    );
    return toCollectionPolicy(policy);
  }

  /** Résultat d'application d'une politique (appliquée ou refusée avec code). */
  async recordPolicyResult(
    agent: AgentIdentity,
    result: { revision: number; status: 'applied' | 'rejected'; code?: string },
    traceId: string,
  ): Promise<{ id: string; revision: number; recordedAt: string }> {
    const { database, clock } = this.runtime;
    const now = clock.now();
    const policy = (
      await database.query<{ id: string }>(
        `SELECT p.id FROM politique p
           JOIN perimetre pe ON pe.org_id = p.org_id AND pe.id = p.perimetre_id
          WHERE p.org_id = $1 AND pe.nature = 'organisation' AND pe.cible_ref = $1 AND p.version = $2`,
        [agent.organizationId, result.revision],
      )
    ).rows[0];
    if (policy === undefined) {
      throw new ProblemException(404, 'POLICY_UNKNOWN', 'Révision de politique inconnue');
    }
    await database.transaction(async (client) => {
      await client.query(
        `INSERT INTO application_politique (org_id, installation_id, politique_id, decision, confirme_le)
         VALUES ($1, $2, $3, $4, $5)
         ON CONFLICT (org_id, installation_id, politique_id)
         DO UPDATE SET decision = EXCLUDED.decision, confirme_le = EXCLUDED.confirme_le`,
        [agent.organizationId, agent.installationId, policy.id, result.status, now],
      );
      if (result.status === 'rejected') {
        await audit(client, {
          at: now,
          category: 'politique',
          action: 'politique refusee par l agent',
          result: `revision ${result.revision}, code ${result.code ?? 'absent'}`,
          author: agent.installationId,
          correlation: traceId,
        });
      }
    });
    return { id: policy.id, revision: result.revision, recordedAt: toContractDate(now) };
  }

  /** Renouvellement avec une nouvelle clé (E2) : 120 jours, l'ancien certificat reste valide jusqu'à son échéance. */
  async renewCertificate(
    agent: AgentIdentity,
    certificateRequest: string,
    traceId: string,
    userAgent: string | undefined,
  ): Promise<{ certificate: string }> {
    const { database, pki, clock } = this.runtime;
    const now = clock.now();
    const recent = await database.query<{ count: string }>(
      'SELECT count(*) AS count FROM certificat WHERE org_id = $1 AND installation_id = $2 AND debut > $3',
      [agent.organizationId, agent.installationId, new Date(now.getTime() - 86_400_000)],
    );
    if (Number(recent.rows[0]?.count ?? 0) >= MAX_RENEWALS_PER_DAY) {
      throw Problems.tooManyRequests(3600);
    }
    const verified = await pki.verifyCertificateRequest(certificateRequest);
    if (verified.keyDigest.equals(agent.keyDigest)) {
      throw Problems.certificateRequestInvalid('Le renouvellement exige une nouvelle clé.');
    }
    const certificate = await pki.issueAgentCertificate(verified.spki, agent.installationId);
    await database.transaction(async (client) => {
      await client.query(
        `INSERT INTO certificat (org_id, id, installation_id, empreinte, debut, expiration, pem)
         VALUES ($1, $2, $3, $4, $5, $6, $7)`,
        [
          agent.organizationId,
          randomUUID(),
          agent.installationId,
          certificate.fingerprint,
          certificate.notBefore,
          certificate.notAfter,
          certificate.pem,
        ],
      );
      await audit(client, {
        at: now,
        category: 'identite',
        action: 'certificat renouvele',
        result: `echeance ${toContractDate(certificate.notAfter)}, agent ${agentVersionOf(userAgent)}`,
        author: agent.installationId,
        correlation: traceId,
      });
    });
    return { certificate: certificate.chainPem };
  }
}
