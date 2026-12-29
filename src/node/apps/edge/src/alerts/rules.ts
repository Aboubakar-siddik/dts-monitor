import { randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { audit } from '../audit/audit';
import type { EdgeContext } from '../bootstrap/edge-context';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import type { Database, Queryable } from '../database/database';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';

/** Nature d'une règle : seuil sur une mesure, santé SMART de l'inventaire ou perte de contact. */
export type RuleKind = 'measurement' | 'smart' | 'contact';
export type RuleSeverity = 'warning' | 'critical';
export type RuleCategory =
  'cpu' | 'memory' | 'disk' | 'smart' | 'temperature' | 'service' | 'network' | 'contact';

/** Indicateurs évalués (colonne regle.indicateur). */
export type RuleMetric =
  'cpu.usage' | 'memory.used' | 'volume.free' | 'temperature' | 'smart' | 'contact';

/** Document `regle.parametres`, version 1 (ADR 0014). */
export interface RuleParameters {
  schema: 1;
  kind: RuleKind;
  category: RuleCategory;
  name: string;
  severity: RuleSeverity;
  enabled: boolean;
  unit?: 'percent' | 'celsius';
  direction?: 'above' | 'below';
  openThreshold?: number;
  recoveryThreshold?: number;
  holdSeconds: number;
  recoverySeconds?: number;
  minimumCoverage?: number;
}

/** Version active d'une règle. */
export interface ActiveRule {
  readonly id: string;
  readonly code: string;
  readonly version: number;
  readonly metric: RuleMetric;
  readonly parameters: RuleParameters;
  readonly createdAt: Date;
}

/** Règle au format du contrat (Rule). */
export interface RuleBody {
  code: string;
  version: number;
  kind: RuleKind;
  category: RuleCategory;
  name: string;
  severity: RuleSeverity;
  enabled: boolean;
  metric?: string;
  unit?: string;
  direction?: string;
  openThreshold?: number;
  recoveryThreshold?: number;
  holdSeconds: number;
  recoverySeconds?: number;
  minimumCoverage?: number;
  updatedAt: string;
}

/** Demande de modification (RuleUpdate du contrat, déjà validée). */
export interface RuleUpdate {
  expectedVersion: number;
  enabled: boolean;
  severity: RuleSeverity;
  openThreshold?: number;
  recoveryThreshold?: number;
  holdSeconds: number;
  recoverySeconds?: number;
  minimumCoverage?: number;
}

function measurement(
  category: RuleCategory,
  name: string,
  severity: RuleSeverity,
  unit: 'percent' | 'celsius',
  direction: 'above' | 'below',
  openThreshold: number,
  recoveryThreshold: number,
  seconds: number,
): RuleParameters {
  return {
    schema: 1,
    kind: 'measurement',
    category,
    name,
    severity,
    enabled: true,
    unit,
    direction,
    openThreshold,
    recoveryThreshold,
    holdSeconds: seconds,
    recoverySeconds: seconds,
    minimumCoverage: 0.6,
  };
}

/** Catalogue initial (ADR 0014, P4), inséré au démarrage pour les codes absents. */
export const DEFAULT_RULES: readonly {
  code: string;
  metric: RuleMetric;
  parameters: RuleParameters;
}[] = [
  {
    code: 'cpu.high',
    metric: 'cpu.usage',
    parameters: measurement(
      'cpu',
      'Processeur surchargé',
      'warning',
      'percent',
      'above',
      90,
      80,
      300,
    ),
  },
  {
    code: 'memory.high',
    metric: 'memory.used',
    parameters: measurement(
      'memory',
      'Mémoire saturée',
      'warning',
      'percent',
      'above',
      90,
      85,
      300,
    ),
  },
  {
    code: 'disk.low',
    metric: 'volume.free',
    parameters: measurement(
      'disk',
      'Disque presque plein',
      'warning',
      'percent',
      'below',
      10,
      15,
      900,
    ),
  },
  {
    code: 'disk.full',
    metric: 'volume.free',
    parameters: measurement('disk', 'Disque saturé', 'critical', 'percent', 'below', 5, 8, 900),
  },
  {
    code: 'temperature.high',
    metric: 'temperature',
    parameters: measurement(
      'temperature',
      'Température excessive',
      'critical',
      'celsius',
      'above',
      90,
      80,
      300,
    ),
  },
  {
    code: 'smart.degraded',
    metric: 'smart',
    parameters: {
      schema: 1,
      kind: 'smart',
      category: 'smart',
      name: 'Santé SMART dégradée',
      severity: 'warning',
      enabled: true,
      holdSeconds: 60,
    },
  },
  {
    code: 'contact.lost',
    metric: 'contact',
    parameters: {
      schema: 1,
      kind: 'contact',
      category: 'contact',
      name: 'Perte de contact',
      severity: 'warning',
      enabled: true,
      holdSeconds: 900,
    },
  },
];

/** Insère la version 1 des règles du catalogue absentes (idempotent, sous verrou consultatif). */
export async function ensureDefaultRules(
  database: Database,
  context: EdgeContext,
  now: Date,
): Promise<void> {
  await database.transaction(async (client) => {
    await client.query('SELECT pg_advisory_xact_lock(72115004)');
    for (const rule of DEFAULT_RULES) {
      await client.query(
        `INSERT INTO regle (org_id, id, code, version, perimetre_id, indicateur, parametres, active, cree_le)
         SELECT $1, $2, $3, 1, $4, $5, $6, true, $7
          WHERE NOT EXISTS (SELECT 1 FROM regle WHERE org_id = $1 AND code = $3)`,
        [
          context.organizationId,
          randomUUID(),
          rule.code,
          context.perimeterId,
          rule.metric,
          JSON.stringify(rule.parameters),
          now,
        ],
      );
    }
  });
}

interface RuleRow {
  id: string;
  code: string;
  version: string;
  indicateur: RuleMetric;
  parametres: RuleParameters;
  cree_le: Date;
}

function toActiveRule(row: RuleRow): ActiveRule {
  return {
    id: row.id,
    code: row.code,
    version: Number(row.version),
    metric: row.indicateur,
    parameters: row.parametres,
    createdAt: row.cree_le,
  };
}

/** Versions actives des règles, dans l'ordre du catalogue puis par code. */
export async function readActiveRules(
  client: Queryable,
  organizationId: string,
): Promise<ActiveRule[]> {
  const rows = await client.query<RuleRow>(
    `SELECT id, code, version, indicateur, parametres, cree_le FROM regle
      WHERE org_id = $1 AND active ORDER BY code`,
    [organizationId],
  );
  const order = DEFAULT_RULES.map((rule) => rule.code);
  return rows.rows
    .map(toActiveRule)
    .sort((left, right) => rank(order, left.code) - rank(order, right.code));
}

function rank(order: readonly string[], code: string): number {
  const index = order.indexOf(code);
  return index < 0 ? order.length : index;
}

/** Règle au format du contrat. */
export function toRuleBody(rule: ActiveRule): RuleBody {
  const parameters = rule.parameters;
  const body: RuleBody = {
    code: rule.code,
    version: rule.version,
    kind: parameters.kind,
    category: parameters.category,
    name: parameters.name,
    severity: parameters.severity,
    enabled: parameters.enabled,
    holdSeconds: parameters.holdSeconds,
    updatedAt: toContractDate(rule.createdAt),
  };
  if (parameters.kind === 'measurement') {
    body.metric = rule.metric;
    body.unit = parameters.unit;
    body.direction = parameters.direction;
    body.openThreshold = parameters.openThreshold;
    body.recoveryThreshold = parameters.recoveryThreshold;
    body.recoverySeconds = parameters.recoverySeconds;
    body.minimumCoverage = parameters.minimumCoverage;
  }
  return body;
}

/**
 * Applique une modification aux paramètres courants et la contrôle : seuils dans le domaine de l'unité, seuil de
 * retour du bon côté du seuil d'ouverture (hystérésis), aucun seuil pour les règles SMART et de contact.
 */
export function applyRuleUpdate(current: RuleParameters, update: RuleUpdate): RuleParameters {
  const next: RuleParameters = {
    ...current,
    enabled: update.enabled,
    severity: update.severity,
    holdSeconds: update.holdSeconds,
  };
  if (current.kind !== 'measurement') {
    if (
      update.openThreshold !== undefined ||
      update.recoveryThreshold !== undefined ||
      update.recoverySeconds !== undefined ||
      update.minimumCoverage !== undefined
    ) {
      throw Problems.invalidRequest(
        'Cette règle n’a pas de seuil : seules la durée et la gravité se modifient.',
      );
    }
    if (current.kind === 'contact' && update.holdSeconds < 300) {
      throw Problems.invalidRequest('La perte de contact se constate après 5 minutes au moins.');
    }
    return next;
  }
  next.openThreshold = update.openThreshold ?? current.openThreshold;
  next.recoveryThreshold = update.recoveryThreshold ?? current.recoveryThreshold;
  next.recoverySeconds = update.recoverySeconds ?? current.recoverySeconds;
  next.minimumCoverage = update.minimumCoverage ?? current.minimumCoverage;
  const open = next.openThreshold ?? Number.NaN;
  const recovery = next.recoveryThreshold ?? Number.NaN;
  const [low, high] = next.unit === 'celsius' ? [0, 150] : [0, 100];
  for (const value of [open, recovery]) {
    if (!Number.isFinite(value) || value < low || value > high) {
      throw Problems.invalidRequest(
        `Les seuils doivent être compris entre ${low} et ${high} ${next.unit === 'celsius' ? '°C' : '%'}.`,
      );
    }
  }
  if (next.direction === 'above' ? recovery >= open : recovery <= open) {
    throw Problems.invalidRequest(
      next.direction === 'above'
        ? 'Le seuil de retour doit être inférieur au seuil d’ouverture.'
        : 'Le seuil de retour doit être supérieur au seuil d’ouverture.',
    );
  }
  return next;
}

/** Lecture et modification des règles (API d'administration locale, provisoire avant les comptes du lot 5.6). */
@Injectable()
export class RulesService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async list(): Promise<{ items: RuleBody[] }> {
    const rules = await readActiveRules(this.runtime.database, this.runtime.context.organizationId);
    return { items: rules.map(toRuleBody) };
  }

  /** Crée la version suivante si la version attendue est la version active ; sans changement, rien n'est créé. */
  async update(code: string, update: RuleUpdate, traceId: string): Promise<RuleBody> {
    const { database, context, clock } = this.runtime;
    const now = clock.now();
    return database.transaction(async (client) => {
      const row = (
        await client.query<RuleRow & { perimetre_id: string }>(
          `SELECT id, code, version, indicateur, parametres, cree_le, perimetre_id FROM regle
            WHERE org_id = $1 AND code = $2 AND active FOR UPDATE`,
          [context.organizationId, code],
        )
      ).rows[0];
      if (row === undefined) {
        throw new ProblemException(404, 'RULE_UNKNOWN', 'Règle inconnue');
      }
      const current = toActiveRule(row);
      if (current.version !== update.expectedVersion) {
        throw Problems.conflict(
          'RULE_VERSION_CONFLICT',
          `La règle a été modifiée entre-temps (version ${current.version}).`,
        );
      }
      const parameters = applyRuleUpdate(current.parameters, update);
      if (JSON.stringify(parameters) === JSON.stringify(current.parameters)) {
        return toRuleBody(current);
      }
      const next: ActiveRule = {
        id: randomUUID(),
        code,
        version: current.version + 1,
        metric: current.metric,
        parameters,
        createdAt: now,
      };
      await client.query('UPDATE regle SET active = false WHERE org_id = $1 AND id = $2', [
        context.organizationId,
        current.id,
      ]);
      await client.query(
        `INSERT INTO regle (org_id, id, code, version, perimetre_id, indicateur, parametres, active, cree_le)
         VALUES ($1, $2, $3, $4, $5, $6, $7, true, $8)`,
        [
          context.organizationId,
          next.id,
          code,
          next.version,
          row.perimetre_id,
          next.metric,
          JSON.stringify(parameters),
          now,
        ],
      );
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'regle d alerte modifiee',
        result: `${code} version ${next.version}${parameters.enabled ? '' : ' (desactivee)'}`,
        correlation: traceId,
      });
      return toRuleBody(next);
    });
  }
}
