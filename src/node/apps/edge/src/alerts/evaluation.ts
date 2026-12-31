import { randomUUID } from 'node:crypto';
import { readActivePolicy } from '../agent/policy';
import { activeOrganizationIds } from '../bootstrap/organization-setup';
import type { Queryable } from '../database/database';
import { VOLUME_CADENCE_SECONDS } from '../history/aggregation';
import { purgeRefusals } from '../parc/refusals';
import type { EdgeRuntime } from '../runtime';
import {
  type ActiveIncident,
  activeIncidents,
  changeIncidentState,
  incidentKey,
  openIncident,
} from './incidents';
import { presenceOf } from './presence';
import { type ActiveRule, type RuleSeverity, readActiveRules } from './rules';

/** Seules les fenêtres finissant à moins de 10 minutes de l'heure du serveur sont évaluées (ADR 0014, P3). */
export const FRESHNESS_MS = 10 * 60_000;
/** Période de réobservation après le démarrage du serveur : pas de perte de contact constatée (P3). */
export const REOBSERVATION_MS = 15 * 60_000;
/** Clôture automatique d'un incident rétabli (P5). */
export const AUTO_CLOSE_MS = 24 * 3_600_000;

/** Compte rendu d'un passage. */
export interface EvaluationReport {
  opened: number;
  reopened: number;
  resolved: number;
  closed: number;
}

/** Constat d'une règle pour un bien et un composant. */
interface Finding {
  assetId: string;
  component: string;
  /** La condition d'ouverture est remplie ; `false` : le retour à la normale est constaté. */
  breached: boolean;
  severity: RuleSeverity;
  comment: string;
}

interface WindowRow {
  bien_id: string;
  component: string;
  open_valid: string;
  open_min: number | null;
  open_max: number | null;
  recovery_valid: string;
  recovery_min: number | null;
  recovery_max: number | null;
}

/**
 * Évalue les règles actives et fait évoluer les incidents : ouverture, réouverture d'un incident rétabli non clos,
 * rétablissement, clôture automatique 24 h après rétablissement. Une absence de mesure ne produit aucun constat.
 * Toute décision est prise avec contrôle de révision : une décision humaine concurrente n'est jamais écrasée.
 */
export async function runEvaluation(runtime: EdgeRuntime): Promise<EvaluationReport> {
  const { database, clock } = runtime;
  const now = clock.now();
  const report: EvaluationReport = { opened: 0, reopened: 0, resolved: 0, closed: 0 };
  for (const organizationId of await activeOrganizationIds(database)) {
    await evaluateOrganization(runtime, organizationId, now, report);
  }
  await purgeRefusals(database, now);
  return report;
}

/** Évaluation d'une organisation, dans sa propre transaction (ADR 0016, O1). */
async function evaluateOrganization(
  runtime: EdgeRuntime,
  organizationId: string,
  now: Date,
  report: EvaluationReport,
): Promise<void> {
  const { database } = runtime;
  const policy = await readActivePolicy(database, organizationId);
  const rules = (await readActiveRules(database, organizationId)).filter(
    (rule) => rule.parameters.enabled,
  );

  await database.transaction(async (client) => {
    await client.query('SELECT pg_advisory_xact_lock(72115005)');
    await endMaintenance(client, organizationId, now);
    const muted = await mutedAssets(client, organizationId);
    for (const rule of rules) {
      let findings: Finding[];
      if (rule.parameters.kind === 'measurement') {
        const cadence =
          rule.metric === 'volume.free' ? VOLUME_CADENCE_SECONDS : policy.parameters.sampleSeconds;
        findings = await measurementFindings(client, organizationId, rule, cadence, now);
      } else if (rule.parameters.kind === 'smart') {
        findings = await smartFindings(client, organizationId, rule);
      } else {
        findings = await contactFindings(
          client,
          organizationId,
          rule,
          now,
          now.getTime() - runtime.startedAt.getTime() >= REOBSERVATION_MS,
        );
      }
      const silenced = rule.parameters.kind === 'contact' ? muted.contact : muted.all;
      await apply(client, organizationId, rule, findings, now, report, silenced);
    }

    const resolved = await client.query<{ id: string; revision: string }>(
      `SELECT inc.id, inc.revision FROM incident inc
        WHERE inc.org_id = $1 AND inc.etat = 'resolved'
          AND (SELECT max(t.date_action) FROM transition t
                WHERE t.org_id = inc.org_id AND t.incident_id = inc.id AND t.etat = 'resolved') <= $2`,
      [organizationId, new Date(now.getTime() - AUTO_CLOSE_MS)],
    );
    for (const row of resolved.rows) {
      if (
        await changeIncidentState(client, organizationId, {
          id: row.id,
          expectedRevision: Number(row.revision),
          state: 'closed',
          at: now,
          actor: 'server',
          comment: 'Clôture automatique 24 h après le rétablissement.',
        })
      ) {
        report.closed += 1;
      }
    }

    await client.query(
      `INSERT INTO etat_traitement (org_id, cle, valeur, mis_a_jour_le) VALUES ($1, 'evaluation', $2, $2)
       ON CONFLICT (org_id, cle) DO UPDATE SET valeur = EXCLUDED.valeur, mis_a_jour_le = EXCLUDED.mis_a_jour_le`,
      [organizationId, now],
    );
  });
}

/**
 * Postes dont les alertes sont suspendues (ADR 0016, O6) : en maintenance ou réformés pour toutes les règles, plus
 * les postes en stock pour la perte de contact. Un incident en cours peut toujours se rétablir.
 */
async function mutedAssets(
  client: Queryable,
  organizationId: string,
): Promise<{ all: ReadonlySet<string>; contact: ReadonlySet<string> }> {
  const rows = await client.query<{ id: string; cycle: string }>(
    "SELECT id, cycle FROM bien WHERE org_id = $1 AND cycle IN ('maintenance', 'retired', 'inStock')",
    [organizationId],
  );
  const all = new Set(rows.rows.filter((row) => row.cycle !== 'inStock').map((row) => row.id));
  const contact = new Set(rows.rows.map((row) => row.id));
  return { all, contact };
}

/** Fin de maintenance prévue atteinte : retour automatique en service, inscrit dans l'historique du poste. */
async function endMaintenance(client: Queryable, organizationId: string, now: Date): Promise<void> {
  const ended = await client.query<{ id: string }>(
    `UPDATE bien SET cycle = 'inService', maintenance_fin = NULL, revision = revision + 1
      WHERE org_id = $1 AND cycle = 'maintenance' AND maintenance_fin IS NOT NULL AND maintenance_fin <= $2
      RETURNING id`,
    [organizationId, now],
  );
  for (const row of ended.rows) {
    await client.query(
      `INSERT INTO evenement_bien (org_id, id, bien_id, date_action, nature, detail, motif, auteur)
       VALUES ($1, $2, $3, $4, 'lifecycle', $5, 'Fin de maintenance prévue atteinte', 'server')`,
      [organizationId, randomUUID(), row.id, now, JSON.stringify({ lifecycle: 'inService' })],
    );
  }
}

async function apply(
  client: Queryable,
  organizationId: string,
  rule: ActiveRule,
  findings: readonly Finding[],
  now: Date,
  report: EvaluationReport,
  silenced: ReadonlySet<string>,
): Promise<void> {
  const incidents = await activeIncidents(client, organizationId, rule.code);
  for (const finding of findings) {
    const existing: ActiveIncident | undefined = incidents.get(
      incidentKey(finding.assetId, finding.component),
    );
    if (finding.breached && silenced.has(finding.assetId)) {
      continue;
    }
    if (finding.breached) {
      if (existing === undefined) {
        await openIncident(client, organizationId, {
          assetId: finding.assetId,
          rule,
          component: finding.component,
          severity: finding.severity,
          at: now,
          comment: finding.comment,
        });
        report.opened += 1;
      } else if (existing.state === 'resolved') {
        if (
          await changeIncidentState(client, organizationId, {
            id: existing.id,
            expectedRevision: existing.revision,
            state: 'open',
            at: now,
            actor: 'server',
            comment: `Condition revenue avant clôture. ${finding.comment}`,
          })
        ) {
          report.reopened += 1;
        }
      } else if (finding.severity === 'critical' && existing.severity !== 'critical') {
        await client.query(
          "UPDATE incident SET gravite = 'critical' WHERE org_id = $1 AND id = $2 AND clos_le IS NULL",
          [organizationId, existing.id],
        );
      }
    } else if (
      existing !== undefined &&
      (existing.state === 'open' || existing.state === 'acknowledged')
    ) {
      if (
        await changeIncidentState(client, organizationId, {
          id: existing.id,
          expectedRevision: existing.revision,
          state: 'resolved',
          at: now,
          actor: 'server',
          comment: finding.comment,
        })
      ) {
        report.resolved += 1;
      }
    }
  }
}

/** Échantillons normalisés (bien, composant, instant, valeur dans l'unité de la règle) de l'indicateur d'une règle. */
function samplesQuery(metric: string): string {
  const raw = (indicator: string) => `
    SELECT se.installation_id, se.composant_ref AS component, o.mesure_le AS at, o.valeur AS value
      FROM observation o
      JOIN serie se ON se.org_id = o.org_id AND se.id = o.serie_id
     WHERE o.org_id = $1 AND o.mesure_le > $2 AND se.indicateur = '${indicator}'`;
  if (metric === 'memory.used') {
    return `
      SELECT u.installation_id, u.component, u.at,
             CASE WHEN u.value IS NOT NULL AND a.value IS NOT NULL AND u.value + a.value > 0
                  THEN 100 * u.value / (u.value + a.value) END AS value
        FROM (${raw('memory.used')}) u
        LEFT JOIN (${raw('memory.available')}) a
          ON a.installation_id = u.installation_id AND a.component = u.component AND a.at = u.at`;
  }
  if (metric === 'volume.free') {
    return `
      SELECT f.installation_id, f.component, f.at,
             CASE WHEN f.value IS NOT NULL AND c.capacity > 0 THEN 100 * f.value / c.capacity END AS value
        FROM (${raw('volume.free')}) f
        LEFT JOIN (
          SELECT DISTINCT ON (v.installation_id, k.modele)
                 v.installation_id, k.modele AS component, (k.attributs->>'capacityBytes')::float8 AS capacity
            FROM inventaire v
            JOIN composant k ON k.org_id = v.org_id AND k.inventaire_id = v.id
           WHERE v.org_id = $1 AND k.type = 'volume' AND k.attributs->>'capacityBytes' ~ '^[0-9]{1,20}$'
           ORDER BY v.installation_id, k.modele, v.releve_le DESC
        ) c ON c.installation_id = f.installation_id AND c.component = f.component`;
  }
  return raw(metric === 'temperature' ? 'temperature' : 'cpu.usage');
}

/**
 * Règle de seuil : pour chaque série, fenêtres d'observation et de retour finissant à la dernière mesure reçue
 * (si elle date de moins de 10 minutes). Ouverture : toutes les valeurs valides au-delà du seuil d'ouverture et
 * assez de mesures ; retour : toutes au-delà du seuil de retour, avec le même minimum.
 */
async function measurementFindings(
  client: Queryable,
  organizationId: string,
  rule: ActiveRule,
  cadenceSeconds: number,
  now: Date,
): Promise<Finding[]> {
  const parameters = rule.parameters;
  const hold = parameters.holdSeconds;
  const recovery = parameters.recoverySeconds ?? hold;
  const since = new Date(now.getTime() - FRESHNESS_MS - Math.max(hold, recovery) * 1000);
  const rows = await client.query<WindowRow>(
    `WITH s AS (${samplesQuery(rule.metric)}),
          fin AS (SELECT installation_id, component, max(at) AS fin FROM s GROUP BY installation_id, component)
     SELECT i.bien_id, s.component,
            count(s.value) FILTER (WHERE s.at > f.fin - make_interval(secs => $3::float8)) AS open_valid,
            min(s.value) FILTER (WHERE s.at > f.fin - make_interval(secs => $3::float8)) AS open_min,
            max(s.value) FILTER (WHERE s.at > f.fin - make_interval(secs => $3::float8)) AS open_max,
            count(s.value) FILTER (WHERE s.at > f.fin - make_interval(secs => $4::float8)) AS recovery_valid,
            min(s.value) FILTER (WHERE s.at > f.fin - make_interval(secs => $4::float8)) AS recovery_min,
            max(s.value) FILTER (WHERE s.at > f.fin - make_interval(secs => $4::float8)) AS recovery_max
       FROM s
       JOIN fin f ON f.installation_id = s.installation_id AND f.component = s.component
       JOIN installation i ON i.org_id = $1 AND i.id = s.installation_id AND i.statut = 'active'
      WHERE f.fin > $5
      GROUP BY i.bien_id, s.component`,
    [organizationId, since, hold, recovery, new Date(now.getTime() - FRESHNESS_MS)],
  );

  const coverage = parameters.minimumCoverage ?? 0.6;
  const openNeeded = Math.max(1, Math.ceil((coverage * hold) / cadenceSeconds));
  const recoveryNeeded = Math.max(1, Math.ceil((coverage * recovery) / cadenceSeconds));
  const open = parameters.openThreshold ?? Number.NaN;
  const back = parameters.recoveryThreshold ?? Number.NaN;
  const above = parameters.direction === 'above';
  const unit = parameters.unit === 'celsius' ? ' °C' : ' %';
  const findings: Finding[] = [];
  for (const row of rows.rows) {
    const openValid = Number(row.open_valid);
    const recoveryValid = Number(row.recovery_valid);
    const openWorst = above ? row.open_min : row.open_max;
    const recoveryWorst = above ? row.recovery_max : row.recovery_min;
    if (
      openValid >= openNeeded &&
      openWorst !== null &&
      (above ? openWorst > open : openWorst < open)
    ) {
      findings.push({
        assetId: row.bien_id,
        component: row.component,
        breached: true,
        severity: parameters.severity,
        comment: `${parameters.name} : ${above ? 'au moins' : 'au plus'} ${format(openWorst)}${unit} sur ${minutes(hold)} (seuil ${format(open)}${unit}, ${openValid} mesures).`,
      });
    } else if (
      recoveryValid >= recoveryNeeded &&
      recoveryWorst !== null &&
      (above ? recoveryWorst < back : recoveryWorst > back)
    ) {
      findings.push({
        assetId: row.bien_id,
        component: row.component,
        breached: false,
        severity: parameters.severity,
        comment: `Retour à la normale : ${above ? 'au plus' : 'au moins'} ${format(recoveryWorst)}${unit} sur ${minutes(recovery)} (seuil de retour ${format(back)}${unit}).`,
      });
    }
  }
  return findings;
}

/** Santé SMART des disques du dernier inventaire de chaque poste actif. */
async function smartFindings(
  client: Queryable,
  organizationId: string,
  rule: ActiveRule,
): Promise<Finding[]> {
  const rows = await client.query<{ bien_id: string; component: string; qualite: string }>(
    `WITH last AS (
       SELECT DISTINCT ON (v.installation_id) v.installation_id, v.id
         FROM inventaire v WHERE v.org_id = $1
        ORDER BY v.installation_id, v.releve_le DESC, v.id
     )
     SELECT i.bien_id, COALESCE(k.serie, k.modele, k.repere) AS component, k.qualite
       FROM last
       JOIN installation i ON i.org_id = $1 AND i.id = last.installation_id AND i.statut = 'active'
       JOIN composant k ON k.org_id = $1 AND k.inventaire_id = last.id AND k.type = 'disk'
      WHERE k.qualite <> 'unknown'`,
    [organizationId],
  );
  return rows.rows.map((row) => {
    const breached = row.qualite === 'degraded' || row.qualite === 'critical';
    return {
      assetId: row.bien_id,
      component: row.component,
      breached,
      severity: row.qualite === 'critical' ? 'critical' : rule.parameters.severity,
      comment: breached
        ? `Disque signalé « ${row.qualite === 'critical' ? 'critique' : 'dégradé'} » par le dernier inventaire.`
        : 'Disque signalé « normal » par le dernier inventaire.',
    };
  });
}

/** Perte de contact non annoncée (veille ou arrêt annoncés exclus) ; aucune ouverture pendant la réobservation. */
async function contactFindings(
  client: Queryable,
  organizationId: string,
  rule: ActiveRule,
  now: Date,
  mayOpen: boolean,
): Promise<Finding[]> {
  const rows = await client.query<{
    bien_id: string;
    derniere_vie: Date | null;
    seuil_secondes: string;
    annonce: string | null;
  }>(
    `SELECT i.bien_id, p.derniere_vie, p.seuil_secondes, p.annonce
       FROM installation i
       JOIN presence p ON p.org_id = i.org_id AND p.installation_id = i.id
      WHERE i.org_id = $1 AND i.statut = 'active'`,
    [organizationId],
  );
  const findings: Finding[] = [];
  for (const row of rows.rows) {
    const presence = presenceOf(row, now);
    if (row.derniere_vie === null) {
      continue;
    }
    const silentMs = now.getTime() - row.derniere_vie.getTime();
    if (presence === 'offline' && mayOpen && silentMs >= rule.parameters.holdSeconds * 1000) {
      findings.push({
        assetId: row.bien_id,
        component: 'agent',
        breached: true,
        severity: rule.parameters.severity,
        comment: `Aucun signe de vie depuis ${Math.round(silentMs / 60_000)} min, sans annonce de veille ni d'arrêt.`,
      });
    } else if (presence === 'online' || presence === 'delayed') {
      findings.push({
        assetId: row.bien_id,
        component: 'agent',
        breached: false,
        severity: rule.parameters.severity,
        comment: 'Contact rétabli : signe de vie reçu.',
      });
    }
  }
  return findings;
}

function format(value: number): string {
  return value.toLocaleString('fr-FR', { maximumFractionDigits: 1 });
}

function minutes(seconds: number): string {
  return seconds % 60 === 0 ? `${seconds / 60} min` : `${seconds} s`;
}
