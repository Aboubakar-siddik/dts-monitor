/**
 * Erreurs au format Problem Details (RFC 9457) du contrat : type, title, status, code, traceId, detail facultatif.
 * Le détail est destiné aux techniciens ; il ne contient jamais de code d'enrôlement, de preuve ni de secret.
 */
export class ProblemException extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    readonly title: string,
    readonly detail?: string,
    readonly headers: Readonly<Record<string, string>> = {},
  ) {
    super(`${status} ${code}`);
    this.name = 'ProblemException';
  }
}

/** Corps d'une réponse d'erreur. */
export interface ProblemBody {
  type: string;
  title: string;
  status: number;
  code: string;
  traceId: string;
  detail?: string;
}

/** Préfixe des types d'erreur (URI stable, non résolue). */
const TYPE_PREFIX = 'https://dts-monitor.local/problems/';

/** Construit le corps d'une erreur ; titre et détail sont tronqués aux longueurs du contrat. */
export function problemBody(
  status: number,
  code: string,
  title: string,
  traceId: string,
  detail?: string,
): ProblemBody {
  const body: ProblemBody = {
    type: TYPE_PREFIX + code.toLowerCase().replaceAll('_', '-'),
    title: title.slice(0, 120),
    status,
    code: code.slice(0, 60),
    traceId,
  };
  if (detail !== undefined && detail.length > 0) {
    body.detail = detail.slice(0, 240);
  }
  return body;
}

/** Erreurs usuelles. */
export const Problems = {
  invalidRequest: (detail?: string) =>
    new ProblemException(400, 'REQUEST_INVALID', 'Requête non conforme au contrat', detail),
  identityRequired: () =>
    new ProblemException(
      401,
      'IDENTITY_REQUIRED',
      'Certificat client requis',
      'Présenter le certificat de l’installation.',
    ),
  adminTokenInvalid: () =>
    new ProblemException(401, 'ADMIN_TOKEN_INVALID', 'Jeton d’administration absent ou invalide'),
  identityInvalid: () =>
    new ProblemException(401, 'IDENTITY_INVALID', 'Certificat client non reconnu'),
  agentRevoked: () =>
    new ProblemException(
      401,
      'AGENT_REVOKED',
      'Installation révoquée',
      'Un nouvel enrôlement est nécessaire.',
    ),
  invitationInvalid: () =>
    new ProblemException(
      403,
      'INVITATION_INVALID',
      'Code d’enrôlement refusé',
      'Code inconnu, expiré ou déjà utilisé.',
    ),
  requestUnknown: () =>
    new ProblemException(404, 'REQUEST_UNKNOWN', 'Demande d’enrôlement inconnue'),
  notFound: () => new ProblemException(404, 'NOT_FOUND', 'Ressource inconnue'),
  conflict: (code: string, detail?: string) =>
    new ProblemException(409, code, 'Conflit avec une demande existante', detail),
  challengeExpired: () =>
    new ProblemException(422, 'CHALLENGE_EXPIRED', 'Défi expiré ou déjà utilisé'),
  proofInvalid: () => new ProblemException(422, 'PROOF_INVALID', 'Preuve de possession invalide'),
  certificateRequestInvalid: (detail: string) =>
    new ProblemException(422, 'CSR_INVALID', 'Demande de certificat refusée', detail),
  tooManyRequests: (retryAfterSeconds: number) =>
    new ProblemException(
      429,
      'TOO_MANY_REQUESTS',
      'Trop de tentatives',
      `Réessayer dans ${retryAfterSeconds} s.`,
      { 'Retry-After': String(retryAfterSeconds) },
    ),
  unavailable: (retryAfterSeconds = 30) =>
    new ProblemException(
      503,
      'SERVICE_UNAVAILABLE',
      'Service momentanément indisponible',
      undefined,
      { 'Retry-After': String(retryAfterSeconds) },
    ),
} as const;
