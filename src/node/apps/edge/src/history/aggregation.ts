import { readActivePolicy } from '../agent/policy';
import { activeOrganizationIds } from '../bootstrap/organization-setup';
import type { EdgeRuntime } from '../runtime';
import { utcDay } from './partitions';

const DAY_MS = 86_400_000;
/** Cadence de la mesure de l'espace libre des volumes côté agent (5 min), indépendante de la politique. */
export const VOLUME_CADENCE_SECONDS = 300;
/** Marge laissée aux lots en cours d'enregistrement : une réception plus récente sera traitée au passage suivant. */
const COMMIT_MARGIN_MS = 2 * 60_000;

/** Compte rendu d'un calcul. */
export interface AggregationReport {
  readonly hours: number;
  readonly days: number;
}

/**
 * Agrégats horaires (heure UTC) et journaliers (jour du fuseau du site) des séries touchées par des réceptions depuis
 * le dernier passage (H2). Valeurs attendues : durée couverte de l'intervalle (jusqu'à maintenant pour l'intervalle en
 * cours) divisée par la cadence de l'indicateur ; une lacune apparaît donc comme un écart entre valides et attendus,
 * jamais comme un zéro. Le repère n'avance qu'après un calcul réussi, dans la même transaction.
 */
export async function runAggregation(runtime: EdgeRuntime): Promise<AggregationReport> {
  let hours = 0;
  let days = 0;
  for (const organizationId of await activeOrganizationIds(runtime.database)) {
    const report = await aggregateOrganization(runtime, organizationId);
    hours += report.hours;
    days += report.days;
  }
  return { hours, days };
}

/**
 * Agrégats d'une organisation (ADR 0016, O1). Les jours suivent le fuseau du plus ancien site actif de
 * l'organisation : des sites d'une même organisation dans des fuseaux différents partagent ce découpage.
 */
async function aggregateOrganization(
  runtime: EdgeRuntime,
  organizationId: string,
): Promise<AggregationReport> {
  const { database, clock, config } = runtime;
  const now = clock.now();
  const bound = new Date(now.getTime() - COMMIT_MARGIN_MS);
  const retentionStart = new Date(utcDay(now).getTime() - config.history.retentionDays * DAY_MS);
  const policy = await readActivePolicy(database, organizationId);
  const zone =
    (
      await database.query<{ fuseau: string }>(
        `SELECT fuseau FROM site WHERE org_id = $1
          ORDER BY archive_le IS NOT NULL, prefixe LIMIT 1`,
        [organizationId],
      )
    ).rows[0]?.fuseau ?? 'UTC';

  return database.transaction(async (client) => {
    const state = (
      await client.query<{ valeur: Date }>(
        "SELECT valeur FROM etat_traitement WHERE org_id = $1 AND cle = 'agregation' FOR UPDATE",
        [organizationId],
      )
    ).rows[0];
    const since = state?.valeur ?? new Date(0);
    if (bound.getTime() <= since.getTime()) {
      return { hours: 0, days: 0 };
    }

    const hours = await client.query<{ serie_id: string; debut: Date }>(
      `WITH touchees AS (
         SELECT DISTINCT o.serie_id, date_trunc('hour', o.mesure_le, 'UTC') AS debut
           FROM observation o
          WHERE o.org_id = $1 AND o.recu_le > $2 AND o.recu_le <= $3 AND o.mesure_le >= $4
       )
       INSERT INTO agregat (org_id, serie_id, debut, duree_s, minimum, maximum, somme, valides, attendus)
       SELECT $1, t.serie_id, t.debut, 3600, min(o.valeur), max(o.valeur), sum(o.valeur), count(o.valeur),
              GREATEST(1, CEIL(EXTRACT(EPOCH FROM (LEAST($6::timestamptz, t.debut + interval '1 hour') - t.debut))
                / CASE WHEN s.indicateur = 'volume.free' THEN $7::numeric ELSE $5::numeric END))::bigint
         FROM touchees t
         JOIN serie s ON s.org_id = $1 AND s.id = t.serie_id
         LEFT JOIN observation o
           ON o.org_id = $1 AND o.serie_id = t.serie_id
          AND o.mesure_le >= t.debut AND o.mesure_le < t.debut + interval '1 hour'
        GROUP BY t.serie_id, t.debut, s.indicateur
       ON CONFLICT (org_id, serie_id, debut, duree_s) DO UPDATE
          SET minimum = EXCLUDED.minimum, maximum = EXCLUDED.maximum, somme = EXCLUDED.somme,
              valides = EXCLUDED.valides, attendus = EXCLUDED.attendus, revision = agregat.revision + 1
       RETURNING serie_id, debut`,
      [
        organizationId,
        since,
        bound,
        retentionStart,
        policy.parameters.sampleSeconds,
        now,
        VOLUME_CADENCE_SECONDS,
      ],
    );

    let days = 0;
    if (hours.rows.length > 0) {
      const daily = await client.query(
        `WITH jours AS (
           SELECT DISTINCT h.serie_id, date_trunc('day', h.debut, $4) AS jour
             FROM unnest($2::uuid[], $3::timestamptz[]) AS h(serie_id, debut)
         )
         INSERT INTO agregat (org_id, serie_id, debut, duree_s, minimum, maximum, somme, valides, attendus)
         SELECT $1, j.serie_id, j.jour, 86400, min(a.minimum), max(a.maximum), sum(a.somme),
                COALESCE(sum(a.valides), 0),
                GREATEST(1, CEIL(EXTRACT(EPOCH FROM (LEAST($5::timestamptz, j.jour + interval '1 day') - j.jour))
                  / CASE WHEN s.indicateur = 'volume.free' THEN $7::numeric ELSE $6::numeric END))::bigint
           FROM jours j
           JOIN serie s ON s.org_id = $1 AND s.id = j.serie_id
           LEFT JOIN agregat a
             ON a.org_id = $1 AND a.serie_id = j.serie_id AND a.duree_s = 3600
            AND a.debut >= j.jour AND a.debut < j.jour + interval '1 day'
          GROUP BY j.serie_id, j.jour, s.indicateur
         ON CONFLICT (org_id, serie_id, debut, duree_s) DO UPDATE
            SET minimum = EXCLUDED.minimum, maximum = EXCLUDED.maximum, somme = EXCLUDED.somme,
                valides = EXCLUDED.valides, attendus = EXCLUDED.attendus, revision = agregat.revision + 1`,
        [
          organizationId,
          hours.rows.map((row) => row.serie_id),
          hours.rows.map((row) => row.debut),
          zone,
          now,
          policy.parameters.sampleSeconds,
          VOLUME_CADENCE_SECONDS,
        ],
      );
      days = daily.rowCount ?? 0;
    }

    await client.query(
      `INSERT INTO etat_traitement (org_id, cle, valeur, mis_a_jour_le) VALUES ($1, 'agregation', $2, $3)
       ON CONFLICT (org_id, cle) DO UPDATE SET valeur = EXCLUDED.valeur, mis_a_jour_le = EXCLUDED.mis_a_jour_le`,
      [organizationId, bound, now],
    );
    return { hours: hours.rows.length, days };
  });
}
