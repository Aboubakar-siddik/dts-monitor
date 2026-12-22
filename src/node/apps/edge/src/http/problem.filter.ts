import { randomUUID } from 'node:crypto';
import {
  type ArgumentsHost,
  Catch,
  type ExceptionFilter,
  HttpException,
  Logger,
} from '@nestjs/common';
import type { Response } from 'express';
import { ProblemException, problemBody } from '../common/problem';
import type { EdgeRequest } from '../runtime';

/** Codes d'erreur réseau ou PostgreSQL signalant une base momentanément indisponible. */
const UNAVAILABLE_CODES = new Set([
  'ECONNREFUSED',
  'ECONNRESET',
  'ETIMEDOUT',
  '57P01',
  '57P03',
  '53300',
]);

/** Envoie une réponse Problem+json. */
export function sendProblem(
  response: Response,
  status: number,
  code: string,
  title: string,
  traceId: string,
  detail?: string,
  headers: Readonly<Record<string, string>> = {},
): void {
  if (response.headersSent) {
    response.end();
    return;
  }
  for (const [name, value] of Object.entries(headers)) {
    response.setHeader(name, value);
  }
  response.setHeader('Cache-Control', 'no-store');
  response
    .status(status)
    .type('application/problem+json')
    .send(JSON.stringify(problemBody(status, code, title, traceId, detail)));
}

/**
 * Traduit toute exception en Problem+json (contrat). Les erreurs inattendues sont journalisées avec leur traceId,
 * sans corps de requête ; le client ne reçoit qu'un message générique.
 */
@Catch()
export class ProblemFilter implements ExceptionFilter {
  private readonly logger = new Logger('ProblemFilter');

  catch(exception: unknown, host: ArgumentsHost): void {
    const context = host.switchToHttp();
    const request = context.getRequest<EdgeRequest>();
    const response = context.getResponse<Response>();
    const traceId = request.traceId ?? randomUUID();

    if (exception instanceof ProblemException) {
      sendProblem(
        response,
        exception.status,
        exception.code,
        exception.title,
        traceId,
        exception.detail,
        exception.headers,
      );
      return;
    }
    if (exception instanceof HttpException) {
      const status = exception.getStatus();
      if (status === 404) {
        sendProblem(response, 404, 'NOT_FOUND', 'Ressource inconnue', traceId);
      } else if (status === 405) {
        sendProblem(response, 405, 'METHOD_NOT_ALLOWED', 'Méthode non permise', traceId);
      } else {
        sendProblem(response, status, `HTTP_${status}`, exception.message || 'Erreur', traceId);
      }
      return;
    }
    const code = (exception as { code?: unknown } | null)?.code;
    if (typeof code === 'string' && (UNAVAILABLE_CODES.has(code) || code.startsWith('08'))) {
      this.logger.warn(`Base de données indisponible (${code}) [trace ${traceId}]`);
      sendProblem(
        response,
        503,
        'SERVICE_UNAVAILABLE',
        'Service momentanément indisponible',
        traceId,
        undefined,
        {
          'Retry-After': '30',
        },
      );
      return;
    }
    this.logger.error(
      `Erreur inattendue [trace ${traceId}] : ${exception instanceof Error ? (exception.stack ?? exception.message) : String(exception)}`,
    );
    sendProblem(response, 500, 'INTERNAL_ERROR', 'Erreur interne du serveur', traceId);
  }
}
