import { Client } from 'pg';
import type { DatabaseConfig } from '../config/edge-config';

/** Compte rendu d'une maintenance des partitions. */
export interface PartitionReport {
  readonly created: string[];
  readonly dropped: string[];
}

const DAY_MS = 86_400_000;
/** Mois d'agrégats conservés (dictionnaire 2.12 : 12 mois glissants). */
export const AGGREGATE_MONTHS = 12;
/** Jours de partitions de mesures créés à l'avance. */
const DAYS_AHEAD = 2;

/** Début du jour UTC. */
export function utcDay(date: Date): Date {
  return new Date(Date.UTC(date.getUTCFullYear(), date.getUTCMonth(), date.getUTCDate()));
}

function utcMonth(date: Date, offset = 0): Date {
  return new Date(Date.UTC(date.getUTCFullYear(), date.getUTCMonth() + offset, 1));
}

function dayName(day: Date): string {
  return `observation_p${day.toISOString().slice(0, 10).replaceAll('-', '')}`;
}

function monthName(month: Date): string {
  return `agregat_p${month.toISOString().slice(0, 7).replace('-', '')}`;
}

/**
 * Partitions de `observation` (jour UTC) et de `agregat` (mois UTC), avec le rôle propriétaire (H1, H2) : création de
 * la veille de la limite de conservation jusqu'à J+2, suppression des partitions entièrement sorties de la
 * conservation. Idempotent ; sous verrou consultatif pour éviter deux maintenances simultanées.
 */
export async function maintainPartitions(
  config: DatabaseConfig,
  now: Date,
  retentionDays: number,
): Promise<PartitionReport> {
  const client = new Client({
    host: config.host,
    port: config.port,
    database: config.name,
    user: config.owner.user,
    password: config.owner.password,
    application_name: 'pc-sentinel-edge-partitions',
    connectionTimeoutMillis: 5_000,
  });
  const created: string[] = [];
  const dropped: string[] = [];
  const schema = `"${config.schema}"`;
  await client.connect();
  try {
    await client.query('SELECT pg_advisory_lock($1, hashtext($2))', [72_115_003, config.schema]);
    try {
      const existing = async (parent: string) =>
        new Set(
          (
            await client.query<{ relname: string }>(
              `SELECT c.relname FROM pg_inherits i
                 JOIN pg_class c ON c.oid = i.inhrelid
                 JOIN pg_class p ON p.oid = i.inhparent
                 JOIN pg_namespace n ON n.oid = p.relnamespace
                WHERE p.relname = $1 AND n.nspname = $2`,
              [parent, config.schema],
            )
          ).rows.map((row) => row.relname),
        );

      const today = utcDay(now);
      const oldestDay = new Date(today.getTime() - (retentionDays + 1) * DAY_MS);
      const lastDay = today.getTime() + DAYS_AHEAD * DAY_MS;
      const days = await existing('observation');
      for (let time = oldestDay.getTime(); time <= lastDay; time += DAY_MS) {
        const day = new Date(time);
        const name = dayName(day);
        if (!days.has(name)) {
          const end = new Date(time + DAY_MS);
          await client.query(
            `CREATE TABLE IF NOT EXISTS ${schema}."${name}" PARTITION OF ${schema}.observation
               FOR VALUES FROM ('${day.toISOString()}') TO ('${end.toISOString()}')`,
          );
          created.push(name);
        }
      }
      for (const name of days) {
        if (name < dayName(oldestDay)) {
          await client.query(`DROP TABLE ${schema}."${name}"`);
          dropped.push(name);
        }
      }

      const months = await existing('agregat');
      const oldestMonth = utcMonth(now, -AGGREGATE_MONTHS);
      for (let offset = -AGGREGATE_MONTHS; offset <= 1; offset += 1) {
        const month = utcMonth(now, offset);
        const name = monthName(month);
        if (!months.has(name)) {
          await client.query(
            `CREATE TABLE IF NOT EXISTS ${schema}."${name}" PARTITION OF ${schema}.agregat
               FOR VALUES FROM ('${month.toISOString()}') TO ('${utcMonth(month, 1).toISOString()}')`,
          );
          created.push(name);
        }
      }
      for (const name of months) {
        if (name < monthName(oldestMonth)) {
          await client.query(`DROP TABLE ${schema}."${name}"`);
          dropped.push(name);
        }
      }
    } finally {
      await client.query('SELECT pg_advisory_unlock($1, hashtext($2))', [
        72_115_003,
        config.schema,
      ]);
    }
  } finally {
    await client.end();
  }
  return { created, dropped };
}
