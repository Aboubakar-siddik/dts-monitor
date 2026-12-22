import { createHash, timingSafeEqual } from 'node:crypto';
import type { TLSSocket } from 'node:tls';
import { type CanActivate, type ExecutionContext, Inject, Injectable } from '@nestjs/common';
import { Problems } from '../common/problem';
import { EDGE_RUNTIME, type EdgeRequest, type EdgeRuntime } from '../runtime';

/** Indique si la requête est arrivée sur le point d'accès HTTPS des agents. */
export function onAgentEndpoint(request: EdgeRequest, runtime: EdgeRuntime): boolean {
  const socket = request.socket as Partial<TLSSocket>;
  return socket.encrypted === true && request.socket.localPort === runtime.ports.agent;
}

/** Indique si la requête est arrivée sur le point d'accès d'administration, depuis la boucle locale. */
export function onAdminEndpoint(request: EdgeRequest, runtime: EdgeRuntime): boolean {
  const socket = request.socket as Partial<TLSSocket>;
  const remote = request.socket.remoteAddress ?? '';
  return (
    socket.encrypted !== true &&
    request.socket.localPort === runtime.ports.admin &&
    (remote === '127.0.0.1' || remote === '::1' || remote === '::ffff:127.0.0.1')
  );
}

/** Opérations d'enrôlement : point d'accès des agents seulement ; certificat client facultatif. */
@Injectable()
export class AgentEndpointGuard implements CanActivate {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  canActivate(context: ExecutionContext): boolean {
    if (!onAgentEndpoint(context.switchToHttp().getRequest<EdgeRequest>(), this.runtime)) {
      throw Problems.notFound();
    }
    return true;
  }
}

/**
 * Opérations de l'agent : certificat client exigé, émis par l'autorité locale (vérifié par TLS), connu en base,
 * non révoqué, installation active. Vérifié à chaque requête : une révocation s'applique aussi aux connexions
 * déjà ouvertes.
 */
@Injectable()
export class AgentIdentityGuard implements CanActivate {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async canActivate(context: ExecutionContext): Promise<boolean> {
    const request = context.switchToHttp().getRequest<EdgeRequest>();
    if (!onAgentEndpoint(request, this.runtime)) {
      throw Problems.notFound();
    }
    const socket = request.socket as TLSSocket;
    const peer = socket.getPeerX509Certificate();
    if (peer === undefined) {
      throw Problems.identityRequired();
    }
    if (!socket.authorized) {
      throw Problems.identityInvalid();
    }
    const fingerprint = createHash('sha256').update(peer.raw).digest();
    const result = await this.runtime.database.query<{
      id: string;
      installation_id: string;
      revoque_le: Date | null;
      statut: string;
      bien_id: string;
    }>(
      `SELECT c.id, c.installation_id, c.revoque_le, i.statut, i.bien_id
         FROM certificat c
         JOIN installation i ON i.org_id = c.org_id AND i.id = c.installation_id
        WHERE c.org_id = $1 AND c.empreinte = $2`,
      [this.runtime.context.organizationId, fingerprint],
    );
    const row = result.rows[0];
    if (row === undefined) {
      throw Problems.identityInvalid();
    }
    if (row.revoque_le !== null || row.statut !== 'active') {
      throw Problems.agentRevoked();
    }
    const spki = peer.publicKey.export({ type: 'spki', format: 'der' });
    request.agent = {
      organizationId: this.runtime.context.organizationId,
      installationId: row.installation_id,
      assetId: row.bien_id,
      certificateId: row.id,
      keyDigest: createHash('sha256').update(spki).digest(),
    };
    return true;
  }
}

/** API d'administration locale : boucle locale, port d'administration, jeton Bearer (comparaison à temps constant). */
@Injectable()
export class AdminGuard implements CanActivate {
  private readonly expected: Buffer;

  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {
    this.expected = createHash('sha256').update(runtime.adminToken, 'utf8').digest();
  }

  canActivate(context: ExecutionContext): boolean {
    const request = context.switchToHttp().getRequest<EdgeRequest>();
    if (!onAdminEndpoint(request, this.runtime)) {
      throw Problems.notFound();
    }
    const header = request.headers.authorization ?? '';
    const match = /^Bearer ([A-Za-z0-9_-]{1,128})$/.exec(header);
    const presented = createHash('sha256')
      .update(match?.[1] ?? '', 'utf8')
      .digest();
    if (match === null || !timingSafeEqual(presented, this.expected)) {
      throw Problems.adminTokenInvalid();
    }
    return true;
  }
}
