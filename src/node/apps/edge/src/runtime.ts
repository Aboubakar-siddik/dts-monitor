import type { Request } from 'express';
import type { EdgeContext } from './bootstrap/edge-context';
import type { Clock } from './common/clock';
import type { FailureLimiter } from './common/failure-limiter';
import type { EdgeConfig } from './config/edge-config';
import type { ContractValidator } from './contract/contract-validator';
import type { Database } from './database/database';
import type { PkiService } from './pki/pki.service';

/** Ports effectivement ouverts (0 dans la configuration = port choisi par le système, utile aux tests). */
export interface EndpointPorts {
  agent: number;
  admin: number;
}

/** Dépendances partagées du serveur, construites avant NestJS (migrations, autorité, contexte). */
export interface EdgeRuntime {
  readonly config: EdgeConfig;
  readonly clock: Clock;
  readonly database: Database;
  readonly pki: PkiService;
  readonly validator: ContractValidator;
  readonly context: EdgeContext;
  readonly adminToken: string;
  readonly ports: EndpointPorts;
  /** Échecs d'enrôlement par adresse : 5 par minute au plus (E5-5). */
  readonly enrollmentFailures: FailureLimiter;
  readonly startedAt: Date;
}

/** Jeton d'injection du contexte d'exécution. */
export const EDGE_RUNTIME = Symbol('EDGE_RUNTIME');

/** Installation authentifiée par son certificat client. */
export interface AgentIdentity {
  readonly organizationId: string;
  readonly installationId: string;
  readonly assetId: string;
  readonly certificateId: string;
  /** SHA-256 de la clé publique du certificat présenté. */
  readonly keyDigest: Buffer;
}

/** Requête enrichie par les intergiciels du serveur. */
export interface EdgeRequest extends Request {
  traceId?: string;
  agent?: AgentIdentity;
}
