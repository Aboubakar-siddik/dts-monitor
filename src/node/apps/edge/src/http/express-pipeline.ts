import { randomUUID } from 'node:crypto';
import type { TLSSocket } from 'node:tls';
import express, { type Express, type NextFunction, type Response } from 'express';
import type { EdgeRequest, EdgeRuntime } from '../runtime';
import { recordRefusal } from '../parc/refusals';
import { onAgentEndpoint } from './guards';
import { sendProblem } from './problem.filter';

/** Taille maximale d'une enveloppe de lots (50 lots au plus, inventaires de 2 000 éléments au plus). */
export const MAX_BATCH_BODY = '16mb';
/** Taille maximale des autres requêtes. */
export const MAX_SMALL_BODY = '64kb';

/**
 * Intergiciels Express placés avant NestJS : identifiant de trace, refus précoce des opérations d'agent sans
 * certificat client valide (avant toute lecture du corps), lecture JSON avec limites par chemin, traduction des
 * erreurs de lecture en Problem+json.
 */
export function configureExpress(app: Express, runtime: EdgeRuntime): void {
  app.disable('x-powered-by');
  app.set('trust proxy', false);
  app.set('etag', false);

  app.use((request: EdgeRequest, response: Response, next: NextFunction) => {
    request.traceId = randomUUID();
    response.setHeader('X-Trace-Id', request.traceId);
    next();
  });

  app.use('/edge/v1/agent', (request: EdgeRequest, response: Response, next: NextFunction) => {
    if (!onAgentEndpoint(request, runtime)) {
      next();
      return;
    }
    const socket = request.socket as TLSSocket;
    const traceId = request.traceId ?? randomUUID();
    const refuse = (reason: 'unknownAuthority' | 'certificateExpired') => {
      // Journal des agents inconnus (ADR 0016, O10) ; un échec d'écriture ne retarde ni ne masque le refus.
      void recordRefusal(runtime, {
        kind: 'connection',
        reason,
        address: request.socket.remoteAddress ?? '',
      }).catch(() => undefined);
    };
    if (socket.getPeerX509Certificate() === undefined) {
      refuse('unknownAuthority');
      sendProblem(response, 401, 'IDENTITY_REQUIRED', 'Certificat client requis', traceId);
      return;
    }
    if (!socket.authorized) {
      refuse(
        String(socket.authorizationError ?? '') === 'CERT_HAS_EXPIRED'
          ? 'certificateExpired'
          : 'unknownAuthority',
      );
      sendProblem(response, 401, 'IDENTITY_INVALID', 'Certificat client non reconnu', traceId);
      return;
    }
    next();
  });

  app.use(
    '/edge/v1/agent/batches',
    express.json({ limit: MAX_BATCH_BODY, strict: true, type: 'application/json' }),
  );
  app.use(express.json({ limit: MAX_SMALL_BODY, strict: true, type: 'application/json' }));

  app.use((error: unknown, request: EdgeRequest, response: Response, next: NextFunction) => {
    const traceId = request.traceId ?? randomUUID();
    const type = (error as { type?: unknown } | null)?.type;
    switch (type) {
      case 'entity.parse.failed':
        sendProblem(
          response,
          400,
          'REQUEST_INVALID',
          'Requête non conforme au contrat',
          traceId,
          'JSON invalide.',
        );
        return;
      case 'entity.too.large':
        sendProblem(response, 413, 'PAYLOAD_TOO_LARGE', 'Requête trop volumineuse', traceId);
        return;
      case 'charset.unsupported':
      case 'encoding.unsupported':
        sendProblem(
          response,
          415,
          'UNSUPPORTED_MEDIA_TYPE',
          'Encodage non pris en charge',
          traceId,
        );
        return;
      default:
        next(error);
    }
  });
}
