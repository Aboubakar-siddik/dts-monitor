import { Inject, Injectable } from '@nestjs/common';
import { readActivePolicy } from '../agent/policy';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import { VOLUME_CADENCE_SECONDS } from './aggregation';

/** Indicateurs du contrat. */
export const METRICS = [
  'cpu.usage',
  'memory.used',
  'memory.available',
  'volume.free',
  'network.rx',
  'network.tx',
  'gpu.usage',
  'temperature',
] as const;

/** Point d'une série (SeriesPoint du contrat). */
export interface SeriesPoint {
  start: string;
  seconds: number;
  validCount: number;
  expectedCount: number;
  average?: number;
  unit: string;
  component: string;
}

/** Page de points (SeriesPointPage du contrat). */
export interface SeriesPointPage {
  items: SeriesPoint[];
  nextCursor?: string;
}

/** Demande de lecture validée. */
export interface SeriesQuery {
  assetId: string;
  metric: (typeof METRICS)[number];
  start: Date;
  end: Date;
  cursor?: string;
  limit: number;
}

const HOUR_MS = 3_600_000;
const DAY_MS = 86_400_000;
/** Seuils de choix du niveau (H3) : brut jusqu'à 24 h, horaire jusqu'à 8 jours, journalier au-delà. */
export const RAW_MAX_MS = DAY_MS;
export const HOURLY_MAX_MS = 8 * DAY_MS;
const MAX_RANGE_MS = 400 * DAY_MS;

interface PointRow {
  component: string;
  unit: string;
  start: Date;
  valides: string;
  attendus: string;
  somme: number | null;
}

/**
 * Lecture d'une série de mesures d'un bien (readSeries, contrat 0.4.0) : niveau d'agrégation choisi selon la durée
 * demandée, points triés par composant puis par date, pagination par curseur (200 points au plus par page). Un point
 * sans valeur valide n'a pas de moyenne : la lacune reste visible.
 */
@Injectable()
export class SeriesService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  /** Valide les paramètres reçus. */
  static parse(assetId: string, query: Record<string, unknown>): SeriesQuery {
    const metric = query.metric;
    if (typeof metric !== 'string' || !(METRICS as readonly string[]).includes(metric)) {
      throw Problems.invalidRequest('metric doit désigner un indicateur du contrat.');
    }
    const start = parseInstant(query.start, 'start');
    const end = parseInstant(query.end, 'end');
    if (end.getTime() <= start.getTime() || end.getTime() - start.getTime() > MAX_RANGE_MS) {
      throw Problems.invalidRequest('end doit suivre start, sur 400 jours au plus.');
    }
    const limitText = query.limit;
    const limit = limitText === undefined ? 200 : Number(limitText);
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
    return { assetId, metric: metric as SeriesQuery['metric'], start, end, cursor, limit };
  }

  async read(organizationId: string, query: SeriesQuery): Promise<SeriesPointPage> {
    const { database } = this.runtime;
    const asset = await database.query('SELECT 1 FROM bien WHERE org_id = $1 AND id = $2', [
      organizationId,
      query.assetId,
    ]);
    if ((asset.rowCount ?? 0) === 0) {
      throw new ProblemException(404, 'ASSET_UNKNOWN', 'Bien inconnu');
    }
    const after = decodeCursor(query.cursor);
    const span = query.end.getTime() - query.start.getTime();
    const policy = await readActivePolicy(database, organizationId);
    const cadence =
      query.metric === 'volume.free' ? VOLUME_CADENCE_SECONDS : policy.parameters.sampleSeconds;
    const values: unknown[] = [
      organizationId,
      query.assetId,
      query.metric,
      query.start,
      query.end,
      after?.component ?? '',
      after?.start ?? new Date(0),
      query.limit + 1,
    ];
    const seriesFilter = `s.org_id = $1 AND s.indicateur = $3
      AND s.installation_id IN (SELECT id FROM installation WHERE org_id = $1 AND bien_id = $2)`;
    const cursorFilter = `($6 = '' OR (s.composant_ref, %START%) > ($6, $7::timestamptz))`;

    let rows: PointRow[];
    let seconds: number;
    if (span <= RAW_MAX_MS) {
      seconds = cadence;
      rows = (
        await database.query<PointRow>(
          `SELECT s.composant_ref AS component, s.unite AS unit, o.mesure_le AS start,
                  CASE WHEN o.valeur IS NULL THEN 0 ELSE 1 END AS valides, 1 AS attendus, o.valeur AS somme
             FROM observation o
             JOIN serie s ON s.org_id = o.org_id AND s.id = o.serie_id
            WHERE ${seriesFilter} AND o.org_id = $1 AND o.mesure_le >= $4 AND o.mesure_le < $5
              AND ${cursorFilter.replace('%START%', 'o.mesure_le')}
            ORDER BY s.composant_ref, o.mesure_le, o.rang
            LIMIT $8`,
          values,
        )
      ).rows;
    } else {
      seconds = span <= HOURLY_MAX_MS ? HOUR_MS / 1000 : DAY_MS / 1000;
      rows = (
        await database.query<PointRow>(
          `SELECT s.composant_ref AS component, s.unite AS unit, a.debut AS start,
                  a.valides, a.attendus, a.somme
             FROM agregat a
             JOIN serie s ON s.org_id = a.org_id AND s.id = a.serie_id
            WHERE ${seriesFilter} AND a.org_id = $1 AND a.duree_s = $9::bigint
              AND a.debut > $4::timestamptz - ($9::bigint * interval '1 second') AND a.debut < $5
              AND ${cursorFilter.replace('%START%', 'a.debut')}
            ORDER BY s.composant_ref, a.debut
            LIMIT $8`,
          [...values, seconds],
        )
      ).rows;
    }

    const page = rows.slice(0, query.limit);
    const items = page.map((row) => toPoint(row, seconds));
    const last = page[page.length - 1];
    return rows.length > query.limit && last !== undefined
      ? { items, nextCursor: encodeCursor(last.component, last.start) }
      : { items };
  }
}

function toPoint(row: PointRow, seconds: number): SeriesPoint {
  const validCount = Number(row.valides);
  const point: SeriesPoint = {
    start: toContractDate(row.start),
    seconds,
    validCount,
    expectedCount: Math.max(validCount, Number(row.attendus)),
    unit: row.unit,
    component: row.component,
  };
  if (validCount > 0 && row.somme !== null) {
    point.average = row.somme / validCount;
  }
  return point;
}

function parseInstant(value: unknown, name: string): Date {
  if (typeof value !== 'string' || !/Z$/.test(value) || Number.isNaN(Date.parse(value))) {
    throw Problems.invalidRequest(`${name} doit être une date UTC (suffixe Z).`);
  }
  return new Date(value);
}

function encodeCursor(component: string, start: Date): string {
  return Buffer.from(JSON.stringify([component, start.toISOString()]), 'utf8').toString(
    'base64url',
  );
}

function decodeCursor(cursor: string | undefined): { component: string; start: Date } | undefined {
  if (cursor === undefined) {
    return undefined;
  }
  try {
    const [component, start] = JSON.parse(Buffer.from(cursor, 'base64url').toString('utf8')) as [
      string,
      string,
    ];
    if (
      typeof component !== 'string' ||
      typeof start !== 'string' ||
      Number.isNaN(Date.parse(start))
    ) {
      throw new Error('curseur');
    }
    return { component, start: new Date(start) };
  } catch {
    throw Problems.invalidRequest('cursor invalide.');
  }
}
