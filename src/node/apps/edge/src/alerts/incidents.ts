import { randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { audit } from '../audit/audit';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import { hasSqlState, type Queryable, SqlState } from '../database/database';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import type { ActiveRule, RuleCategory, RuleSeverity } from './rules';

/** État d'un incident (ADR 0014, P5). */
export type IncidentState = 'open' | 'acknowledged' | 'resolved' | 'closed';
/** Auteur d'une transition. */
export type IncidentActor = 'server' | 'localAdministrator' | 'user';

/** Incident au format du contrat (Incident). */
export interface IncidentBody {
  id: string;
  assetId: string;
  category: RuleCategory;
  state: IncidentState;
  severity: RuleSeverity;
  openedAt: string;
  revision: number;
  ruleCode: string;
  ruleVersion: number;
  component: string;
  acknowledgedAt?: string;
  resolvedAt?: string;
  closedAt?: string;
}

/** Transition au format du contrat (IncidentTransition). */
export interface IncidentTransitionBody {
  revision: number;
  at: string;
  state: IncidentState;
  actor: IncidentActor;
  comment?: string;
}

/** Incident non clos connu du moteur d'évaluation. */
export interface ActiveIncident {
  readonly id: string;
  readonly assetId: string;
  readonly component: string;
  readonly state: IncidentState;
  readonly severity: RuleSeverity;
  readonly revision: number;
}

/** Ouvre un incident et sa première transition (révision 1). */
export async function openIncident(
  client: Queryable,
  organizationId: string,
  input: {
    assetId: string;
    rule: ActiveRule;
    component: string;
    severity: RuleSeverity;
    at: Date;
    comment: string;
  },
): Promise<string> {
  const id = randomUUID();
  await client.query(
    `INSERT INTO incident (org_id, id, bien_id, regle_id, code_regle, composant_ref, ouvert_le, etat, gravite, revision)
     VALUES ($1, $2, $3, $4, $5, $6, $7, 'open', $8, 1)`,
    [
      organizationId,
      id,
      input.assetId,
      input.rule.id,
      input.rule.code,
      input.component.slice(0, 100),
      input.at,
      input.severity,
    ],
  );
  await insertTransition(client, organizationId, id, 1, input.at, 'open', 'server', input.comment);
  return id;
}

/**
 * Change l'état d'un incident si sa révision est toujours `expectedRevision` (sinon `false` : une autre décision est
 * passée entre-temps) ; la transition est enregistrée avec la nouvelle révision.
 */
export async function changeIncidentState(
  client: Queryable,
  organizationId: string,
  input: {
    id: string;
    expectedRevision: number;
    state: IncidentState;
    at: Date;
    actor: IncidentActor;
    comment?: string;
  },
): Promise<boolean> {
  const updated = await client.query(
    `UPDATE incident
        SET etat = $4, revision = revision + 1,
            clos_le = CASE WHEN $4 = 'closed' THEN $5::timestamptz ELSE NULL END
      WHERE org_id = $1 AND id = $2 AND revision = $3`,
    [organizationId, input.id, input.expectedRevision, input.state, input.at],
  );
  if ((updated.rowCount ?? 0) === 0) {
    return false;
  }
  await insertTransition(
    client,
    organizationId,
    input.id,
    input.expectedRevision + 1,
    input.at,
    input.state,
    input.actor,
    input.comment,
  );
  return true;
}

async function insertTransition(
  client: Queryable,
  organizationId: string,
  incidentId: string,
  revision: number,
  at: Date,
  state: IncidentState,
  actor: IncidentActor,
  comment: string | undefined,
): Promise<void> {
  await client.query(
    `INSERT INTO transition (org_id, id, incident_id, revision, date_action, etat, acteur, commentaire)
     VALUES ($1, $2, $3, $4, $5, $6, $7, $8)`,
    [
      organizationId,
      randomUUID(),
      incidentId,
      revision,
      at,
      state,
      actor,
      comment === undefined || comment.length === 0 ? null : comment.slice(0, 500),
    ],
  );
}

/** Incidents non clos d'une règle, indexés par « bien|composant ». */
export async function activeIncidents(
  client: Queryable,
  organizationId: string,
  code: string,
): Promise<Map<string, ActiveIncident>> {
  const rows = await client.query<{
    id: string;
    bien_id: string;
    composant_ref: string;
    etat: IncidentState;
    gravite: RuleSeverity;
    revision: string;
  }>(
    `SELECT id, bien_id, composant_ref, etat, gravite, revision FROM incident
      WHERE org_id = $1 AND code_regle = $2 AND clos_le IS NULL`,
    [organizationId, code],
  );
  return new Map(
    rows.rows.map((row) => [
      incidentKey(row.bien_id, row.composant_ref),
      {
        id: row.id,
        assetId: row.bien_id,
        component: row.composant_ref,
        state: row.etat,
        severity: row.gravite,
        revision: Number(row.revision),
      },
    ]),
  );
}

/** Clé d'unicité d'un incident non clos pour une règle. */
export function incidentKey(assetId: string, component: string): string {
  return `${assetId}|${component.slice(0, 100)}`;
}

interface IncidentRow {
  id: string;
  bien_id: string;
  code_regle: string;
  composant_ref: string;
  ouvert_le: Date;
  clos_le: Date | null;
  etat: IncidentState;
  gravite: RuleSeverity;
  revision: string;
  regle_version: string;
  categorie: RuleCategory;
  pris_le: Date | null;
  retabli_le: Date | null;
}

/** Lecture d'un incident : dates de prise en charge et de rétablissement du cycle en cours (après la dernière ouverture). */
const INCIDENT_SELECT = `
  SELECT inc.id, inc.bien_id, inc.code_regle, inc.composant_ref, inc.ouvert_le, inc.clos_le, inc.etat, inc.gravite,
         inc.revision, r.version AS regle_version, r.parametres->>'category' AS categorie,
         (SELECT max(t.date_action) FROM transition t
           WHERE t.org_id = inc.org_id AND t.incident_id = inc.id AND t.etat = 'acknowledged'
             AND t.revision > (SELECT max(o.revision) FROM transition o
                                WHERE o.org_id = inc.org_id AND o.incident_id = inc.id AND o.etat = 'open')) AS pris_le,
         (SELECT max(t.date_action) FROM transition t
           WHERE t.org_id = inc.org_id AND t.incident_id = inc.id AND t.etat = 'resolved'
             AND t.revision > (SELECT max(o.revision) FROM transition o
                                WHERE o.org_id = inc.org_id AND o.incident_id = inc.id AND o.etat = 'open')) AS retabli_le
    FROM incident inc
    JOIN regle r ON r.org_id = inc.org_id AND r.id = inc.regle_id
   WHERE inc.org_id = $1`;

function toIncidentBody(row: IncidentRow): IncidentBody {
  const body: IncidentBody = {
    id: row.id,
    assetId: row.bien_id,
    category: row.categorie,
    state: row.etat,
    severity: row.gravite,
    openedAt: toContractDate(row.ouvert_le),
    revision: Number(row.revision),
    ruleCode: row.code_regle,
    ruleVersion: Number(row.regle_version),
    component: row.composant_ref,
  };
  if (row.pris_le !== null && row.etat !== 'open') {
    body.acknowledgedAt = toContractDate(row.pris_le);
  }
  if (row.retabli_le !== null && (row.etat === 'resolved' || row.etat === 'closed')) {
    body.resolvedAt = toContractDate(row.retabli_le);
  }
  if (row.clos_le !== null) {
    body.closedAt = toContractDate(row.clos_le);
  }
  return body;
}

/** Filtre de la liste des incidents. */
export interface IncidentQuery {
  state?: IncidentState;
  active?: boolean;
  assetId?: string;
  cursor?: string;
  limit: number;
}

const STATES: readonly IncidentState[] = ['open', 'acknowledged', 'resolved', 'closed'];
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * Incidents (API d'administration locale, provisoire avant les sessions de techniciens du lot 5.6) : liste, détail
 * avec transitions, prise en charge, clôture et réouverture avec contrôle de révision (`If-Match`).
 */
@Injectable()
export class IncidentsService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  /** Valide les paramètres de liste (`state`, `active=true`, `assetId`, `cursor`, `limit`). */
  static parse(query: Record<string, unknown>): IncidentQuery {
    const state = query.state;
    if (
      state !== undefined &&
      (typeof state !== 'string' || !STATES.includes(state as IncidentState))
    ) {
      throw Problems.invalidRequest('state doit valoir open, acknowledged, resolved ou closed.');
    }
    const active = query.active;
    if (active !== undefined && active !== 'true' && active !== 'false') {
      throw Problems.invalidRequest('active doit valoir true ou false.');
    }
    const assetId = query.assetId;
    if (assetId !== undefined && (typeof assetId !== 'string' || !UUID.test(assetId))) {
      throw Problems.invalidRequest('assetId doit être un UUID.');
    }
    const limit = query.limit === undefined ? 100 : Number(query.limit);
    if (!Number.isInteger(limit) || limit < 1 || limit > 200) {
      throw Problems.invalidRequest('limit doit être compris entre 1 et 200.');
    }
    const cursor = query.cursor;
    if (
      cursor !== undefined &&
      (typeof cursor !== 'string' || cursor.length === 0 || cursor.length > 512)
    ) {
      throw Problems.invalidRequest('cursor invalide.');
    }
    return {
      state: state as IncidentState | undefined,
      active: active === undefined ? undefined : active === 'true',
      assetId: (assetId as string | undefined)?.toLowerCase(),
      cursor,
      limit,
    };
  }

  /** Incidents du plus récent au plus ancien (date d'ouverture), pages de 200 au plus. */
  async list(
    organizationId: string,
    query: IncidentQuery,
  ): Promise<{ items: IncidentBody[]; nextCursor?: string }> {
    const { database } = this.runtime;
    const after = decodeCursor(query.cursor);
    const rows = await database.query<IncidentRow>(
      `${INCIDENT_SELECT}
         AND ($2::text IS NULL OR inc.etat = $2)
         AND ($3::boolean IS NULL OR (inc.clos_le IS NULL) = $3)
         AND ($4::uuid IS NULL OR inc.bien_id = $4)
         AND ($5::timestamptz IS NULL OR (inc.ouvert_le, inc.id) < ($5, $6::uuid))
       ORDER BY inc.ouvert_le DESC, inc.id DESC
       LIMIT $7`,
      [
        organizationId,
        query.state ?? null,
        query.active ?? null,
        query.assetId ?? null,
        after?.openedAt ?? null,
        after?.id ?? null,
        query.limit + 1,
      ],
    );
    const page = rows.rows.slice(0, query.limit);
    const items = page.map(toIncidentBody);
    const last = page[page.length - 1];
    return rows.rows.length > query.limit && last !== undefined
      ? { items, nextCursor: encodeCursor(last.ouvert_le, last.id) }
      : { items };
  }

  /** Incident et historique de ses transitions. */
  async detail(
    organizationId: string,
    id: string,
  ): Promise<{ incident: IncidentBody; transitions: IncidentTransitionBody[] }> {
    const { database } = this.runtime;
    const incident = await this.read(database, organizationId, id);
    const transitions = await database.query<{
      revision: string;
      date_action: Date;
      etat: IncidentState;
      acteur: IncidentActor;
      commentaire: string | null;
    }>(
      `SELECT revision, date_action, etat, acteur, commentaire FROM transition
        WHERE org_id = $1 AND incident_id = $2 ORDER BY revision`,
      [organizationId, id],
    );
    return {
      incident,
      transitions: transitions.rows.map((row) => {
        const body: IncidentTransitionBody = {
          revision: Number(row.revision),
          at: toContractDate(row.date_action),
          state: row.etat,
          actor: row.acteur,
        };
        if (row.commentaire !== null) {
          body.comment = row.commentaire;
        }
        return body;
      }),
    };
  }

  /**
   * Décision humaine (Transition du contrat) : prise en charge d'un incident ouvert, clôture d'un incident non clos,
   * réouverture d'un incident rétabli ou clos. La révision attendue (`If-Match: "n"`) protège contre une décision
   * concurrente, y compris celle du serveur.
   */
  async transition(
    organizationId: string,
    id: string,
    ifMatch: string | undefined,
    request: { action: 'acknowledge' | 'assign' | 'close' | 'reopen'; comment?: string },
    traceId: string,
  ): Promise<IncidentBody> {
    if (ifMatch === undefined) {
      throw new ProblemException(428, 'PRECONDITION_REQUIRED', 'En-tête If-Match requis');
    }
    const match = /^"(\d{1,15})"$/.exec(ifMatch.trim());
    if (match === null) {
      throw Problems.invalidRequest(
        'If-Match doit contenir la révision entre guillemets, par exemple "3".',
      );
    }
    const expected = Number(match[1]);
    if (request.action === 'assign') {
      throw new ProblemException(
        422,
        'ASSIGNMENT_UNAVAILABLE',
        'Attribution indisponible',
        'L’attribution à un technicien arrive avec les comptes (lot 5.6).',
      );
    }
    const action = request.action;
    const { database, clock } = this.runtime;
    const now = clock.now();
    await database.transaction(async (client) => {
      const current = await this.read(client, organizationId, id);
      if (current.revision !== expected) {
        throw new ProblemException(
          412,
          'PRECONDITION_FAILED',
          'Incident modifié entre-temps',
          `Révision actuelle : ${current.revision}.`,
        );
      }
      const target = nextState(current.state, action);
      try {
        const changed = await changeIncidentState(client, organizationId, {
          id,
          expectedRevision: expected,
          state: target,
          at: now,
          actor: 'localAdministrator',
          comment: request.comment,
        });
        if (!changed) {
          throw new ProblemException(412, 'PRECONDITION_FAILED', 'Incident modifié entre-temps');
        }
      } catch (error) {
        if (hasSqlState(error, SqlState.uniqueViolation)) {
          throw Problems.conflict(
            'INCIDENT_DUPLICATE',
            'Un autre incident est déjà actif pour ce poste, cette règle et ce composant.',
          );
        }
        throw error;
      }
      await audit(client, {
        at: now,
        category: 'administration',
        action: `incident ${action}`,
        result: `incident ${id} : ${current.state} -> ${target}`,
        correlation: traceId,
      });
    });
    return this.read(database, organizationId, id);
  }

  private async read(client: Queryable, organizationId: string, id: string): Promise<IncidentBody> {
    const row = (
      await client.query<IncidentRow>(`${INCIDENT_SELECT} AND inc.id = $2`, [organizationId, id])
    ).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'INCIDENT_UNKNOWN', 'Incident inconnu');
    }
    return toIncidentBody(row);
  }
}

function nextState(
  state: IncidentState,
  action: 'acknowledge' | 'close' | 'reopen',
): IncidentState {
  if (action === 'acknowledge' && state === 'open') {
    return 'acknowledged';
  }
  if (action === 'close' && state !== 'closed') {
    return 'closed';
  }
  if (action === 'reopen' && (state === 'resolved' || state === 'closed')) {
    return 'open';
  }
  throw Problems.conflict(
    'INCIDENT_STATE',
    `Action « ${action} » impossible sur un incident « ${state} ».`,
  );
}

function encodeCursor(openedAt: Date, id: string): string {
  return Buffer.from(JSON.stringify([openedAt.toISOString(), id]), 'utf8').toString('base64url');
}

function decodeCursor(cursor: string | undefined): { openedAt: Date; id: string } | undefined {
  if (cursor === undefined) {
    return undefined;
  }
  try {
    const [openedAt, id] = JSON.parse(Buffer.from(cursor, 'base64url').toString('utf8')) as [
      string,
      string,
    ];
    if (
      typeof openedAt !== 'string' ||
      Number.isNaN(Date.parse(openedAt)) ||
      typeof id !== 'string' ||
      !UUID.test(id)
    ) {
      throw new Error('curseur');
    }
    return { openedAt: new Date(openedAt), id };
  } catch {
    throw Problems.invalidRequest('cursor invalide.');
  }
}
