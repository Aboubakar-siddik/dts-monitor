import { randomUUID } from 'node:crypto';
import { Inject, Injectable, Logger } from '@nestjs/common';
import { canonicalDigest } from '../common/canonical-json';
import { toContractDate } from '../common/clock';
import { Problems } from '../common/problem';
import { SqlState, hasSqlState, isIntegrityViolation, type Queryable } from '../database/database';
import { utcDay } from '../history/partitions';
import { type AgentIdentity, EDGE_RUNTIME, type EdgeRuntime } from '../runtime';

const DAY_MS = 86_400_000;

/** Résultat d'un lot (DeliveryResult du contrat). */
export interface DeliveryResult {
  id: string;
  status: 'accepted' | 'duplicate' | 'retry' | 'rejected' | 'conflict';
  code?: string;
  retryAfterSeconds?: number;
}

interface Observation {
  metric: string;
  component: string;
  measuredAt: string;
  unit: string;
  quality: string;
  value?: number;
}

interface InventoryItem {
  kind: string;
  label: string;
  manufacturer?: string;
  version?: string;
  serial?: string;
  capacityBytes?: string;
  mac?: string;
  addresses?: string[];
  health?: string;
  attributes?: Record<string, string>;
}

interface LocalBatch {
  id: string;
  sequence: string;
  schemaVersion: number;
  payload:
    | { kind: 'measurements'; observations: Observation[] }
    | {
        kind: 'inventory';
        snapshot: {
          observedAt: string;
          coverage: string;
          hostName?: string;
          items: InventoryItem[];
        };
      };
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const MAX_SEQUENCE = 9_223_372_036_854_775_807n;
const COMPONENT_KINDS = new Set(['system', 'cpu', 'memory', 'board', 'gpu', 'disk', 'volume']);
const SOFTWARE_KINDS = new Set(['software', 'service', 'driver']);
/** Délai proposé à l'agent quand la base est momentanément indisponible pour un lot. */
const STORAGE_RETRY_SECONDS = 30;

/**
 * Réception des lots de l'agent (receiveLocalBatches) : chaque lot est validé, dédoublonné par son identifiant et
 * l'empreinte canonique de son contenu, puis enregistré dans sa propre transaction. Un lot n'en bloque pas un autre.
 */
@Injectable()
export class BatchIngestionService {
  private readonly logger = new Logger('BatchIngestion');

  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  /** Vérifie l'enveloppe : 1 à 50 lots, chacun identifié ; sinon la requête entière est refusée. */
  static checkEnvelope(body: unknown): unknown[] {
    if (body === null || typeof body !== 'object' || Array.isArray(body)) {
      throw Problems.invalidRequest('Objet { batches } attendu.');
    }
    const keys = Object.keys(body);
    const batches = (body as { batches?: unknown }).batches;
    if (keys.length !== 1 || !Array.isArray(batches) || batches.length < 1 || batches.length > 50) {
      throw Problems.invalidRequest('/batches doit contenir de 1 à 50 lots.');
    }
    for (const batch of batches) {
      const id = (batch as { id?: unknown } | null)?.id;
      if (typeof id !== 'string' || !UUID.test(id)) {
        throw Problems.invalidRequest('Chaque lot doit porter un identifiant UUID.');
      }
    }
    return batches;
  }

  async receive(
    agent: AgentIdentity,
    batches: unknown[],
  ): Promise<{ receivedAt: string; results: DeliveryResult[] }> {
    const receivedAt = this.runtime.clock.now();
    const results: DeliveryResult[] = [];
    for (const batch of batches) {
      results.push(await this.receiveOne(agent, batch, receivedAt));
    }
    return { receivedAt: toContractDate(receivedAt), results };
  }

  private async receiveOne(
    agent: AgentIdentity,
    raw: unknown,
    receivedAt: Date,
  ): Promise<DeliveryResult> {
    const id = (raw as { id: string }).id.toLowerCase();
    const outcome = this.runtime.validator.validate('LocalBatch', raw);
    if (!outcome.valid) {
      return { id, status: 'rejected', code: 'SCHEMA_INVALID' };
    }
    const batch = raw as LocalBatch;
    const sequence = BigInt(batch.sequence);
    if (sequence > MAX_SEQUENCE) {
      return { id, status: 'rejected', code: 'SEQUENCE_INVALID' };
    }
    const digest = canonicalDigest({
      sequence: batch.sequence,
      schemaVersion: batch.schemaVersion,
      payload: batch.payload,
    });

    for (let attempt = 1; ; attempt += 1) {
      try {
        return await this.runtime.database.transaction((client) =>
          this.store(client, agent, { ...batch, id }, sequence, digest, receivedAt),
        );
      } catch (error) {
        if (hasSqlState(error, SqlState.uniqueViolation) && attempt < 2) {
          // Lot identique reçu en parallèle : la seconde évaluation le classe en doublon ou en conflit.
          continue;
        }
        if (isIntegrityViolation(error)) {
          return { id, status: 'rejected', code: 'DATA_INVALID' };
        }
        this.logger.warn(`Lot ${id} non enregistré : ${(error as Error).message}`);
        return {
          id,
          status: 'retry',
          code: 'STORAGE_BUSY',
          retryAfterSeconds: STORAGE_RETRY_SECONDS,
        };
      }
    }
  }

  private async store(
    client: Queryable,
    agent: AgentIdentity,
    batch: LocalBatch,
    sequence: bigint,
    digest: Buffer,
    receivedAt: Date,
  ): Promise<DeliveryResult> {
    const known = (
      await client.query<{ sequence: string; empreinte: Buffer }>(
        'SELECT sequence, empreinte FROM reception WHERE org_id = $1 AND installation_id = $2 AND lot_ref = $3',
        [agent.organizationId, agent.installationId, batch.id],
      )
    ).rows[0];
    if (known !== undefined) {
      return BigInt(known.sequence) === sequence && known.empreinte.equals(digest)
        ? { id: batch.id, status: 'duplicate' }
        : { id: batch.id, status: 'conflict', code: 'BATCH_CONFLICT' };
    }
    const sequenceOwner = await client.query(
      'SELECT 1 FROM reception WHERE org_id = $1 AND installation_id = $2 AND sequence = $3',
      [agent.organizationId, agent.installationId, sequence.toString()],
    );
    if ((sequenceOwner.rowCount ?? 0) > 0) {
      return { id: batch.id, status: 'conflict', code: 'SEQUENCE_REUSED' };
    }
    await client.query(
      `INSERT INTO reception (org_id, id, installation_id, lot_ref, sequence, empreinte, recu_le)
       VALUES ($1, $2, $3, $4, $5, $6, $7)`,
      [
        agent.organizationId,
        randomUUID(),
        agent.installationId,
        batch.id,
        sequence.toString(),
        digest,
        receivedAt,
      ],
    );
    if (batch.payload.kind === 'measurements') {
      await this.storeMeasurements(client, agent, batch.id, batch.payload.observations, receivedAt);
    } else {
      await this.storeInventory(client, agent, batch.id, batch.payload.snapshot);
    }
    return { id: batch.id, status: 'accepted' };
  }

  private async storeMeasurements(
    client: Queryable,
    agent: AgentIdentity,
    lotId: string,
    received: Observation[],
    receivedAt: Date,
  ): Promise<void> {
    // Fenêtre conservée (ADR 0013) : plus ancien que la conservation ou daté de plus d'un jour dans le futur → ignoré ;
    // le rang d'origine dans le lot est conservé.
    const oldest =
      utcDay(receivedAt).getTime() - this.runtime.config.history.retentionDays * DAY_MS;
    const newest = receivedAt.getTime() + DAY_MS;
    const kept = received
      .map((observation, rank) => ({ observation, rank, at: Date.parse(observation.measuredAt) }))
      .filter((item) => item.at >= oldest && item.at <= newest);
    if (kept.length === 0) {
      return;
    }
    const observations = kept.map((item) => item.observation);
    const series = new Map<string, { metric: string; component: string; unit: string }>();
    for (const observation of observations) {
      series.set(seriesKey(observation.metric, observation.component), {
        metric: observation.metric,
        component: observation.component,
        unit: observation.unit,
      });
    }
    const entries = [...series.values()];
    await client.query(
      `INSERT INTO serie (org_id, id, installation_id, indicateur, composant_ref, unite)
       SELECT $1, s.id, $2, s.indicateur, s.composant_ref, s.unite
         FROM unnest($3::uuid[], $4::text[], $5::text[], $6::text[]) AS s(id, indicateur, composant_ref, unite)
       ON CONFLICT (org_id, installation_id, indicateur, composant_ref) DO NOTHING`,
      [
        agent.organizationId,
        agent.installationId,
        entries.map(() => randomUUID()),
        entries.map((entry) => entry.metric),
        entries.map((entry) => entry.component),
        entries.map((entry) => entry.unit),
      ],
    );
    const rows = await client.query<{ id: string; indicateur: string; composant_ref: string }>(
      `SELECT s.id, s.indicateur, s.composant_ref
         FROM serie s
         JOIN unnest($3::text[], $4::text[]) AS k(indicateur, composant_ref)
           ON k.indicateur = s.indicateur AND k.composant_ref = s.composant_ref
        WHERE s.org_id = $1 AND s.installation_id = $2`,
      [
        agent.organizationId,
        agent.installationId,
        entries.map((entry) => entry.metric),
        entries.map((entry) => entry.component),
      ],
    );
    const ids = new Map(
      rows.rows.map((row) => [seriesKey(row.indicateur, row.composant_ref), row.id]),
    );
    await client.query(
      `INSERT INTO observation (org_id, serie_id, mesure_le, lot_ref, rang, recu_le, valeur, qualite)
       SELECT $1, o.serie_id, o.mesure_le, $2, o.rang, $3, o.valeur, o.qualite
         FROM unnest($4::uuid[], $5::timestamptz[], $6::bigint[], $7::float8[], $8::text[])
              AS o(serie_id, mesure_le, rang, valeur, qualite)`,
      [
        agent.organizationId,
        lotId,
        receivedAt,
        observations.map((observation) =>
          ids.get(seriesKey(observation.metric, observation.component)),
        ),
        observations.map((observation) => observation.measuredAt),
        kept.map((item) => item.rank),
        observations.map((observation) =>
          observation.quality === 'valid' ? (observation.value ?? null) : null,
        ),
        observations.map((observation) => observation.quality),
      ],
    );
  }

  private async storeInventory(
    client: Queryable,
    agent: AgentIdentity,
    lotId: string,
    snapshot: { observedAt: string; coverage: string; hostName?: string; items: InventoryItem[] },
  ): Promise<void> {
    const inventoryId = randomUUID();
    await client.query(
      `INSERT INTO inventaire (org_id, id, installation_id, lot_ref, releve_le, couverture, nom_hote)
       VALUES ($1, $2, $3, $4, $5, $6, $7)`,
      [
        agent.organizationId,
        inventoryId,
        agent.installationId,
        lotId,
        snapshot.observedAt,
        snapshot.coverage,
        snapshot.hostName ?? null,
      ],
    );

    const components = snapshot.items.filter((item) => COMPONENT_KINDS.has(item.kind));
    const componentKeys = uniqueKeys(components.map((item) => `${item.kind}:${item.label}`));
    if (components.length > 0) {
      await client.query(
        `INSERT INTO composant (org_id, id, inventaire_id, repere, type, modele, serie, qualite, attributs)
         SELECT $1, c.id, $2, c.repere, c.type, c.modele, c.serie, c.qualite, c.attributs
           FROM unnest($3::uuid[], $4::text[], $5::text[], $6::text[], $7::text[], $8::text[], $9::jsonb[])
                AS c(id, repere, type, modele, serie, qualite, attributs)`,
        [
          agent.organizationId,
          inventoryId,
          components.map(() => randomUUID()),
          componentKeys,
          components.map((item) => item.kind),
          components.map((item) => item.label),
          components.map((item) => item.serial ?? null),
          components.map((item) => item.health ?? 'unknown'),
          components.map((item) => JSON.stringify(componentAttributes(item))),
        ],
      );
    }

    const interfaces = snapshot.items.filter((item) => item.kind === 'network');
    if (interfaces.length > 0) {
      await client.query(
        `INSERT INTO interface_reseau (org_id, id, inventaire_id, repere, mac, adresses, etat)
         SELECT $1, n.id, $2, n.repere, n.mac, n.adresses, n.etat
           FROM unnest($3::uuid[], $4::text[], $5::text[], $6::jsonb[], $7::text[])
                AS n(id, repere, mac, adresses, etat)`,
        [
          agent.organizationId,
          inventoryId,
          interfaces.map(() => randomUUID()),
          uniqueKeys(interfaces.map((item) => item.label)),
          interfaces.map((item) => item.mac ?? null),
          interfaces.map((item) => JSON.stringify(item.addresses ?? [])),
          interfaces.map((item) => item.health ?? 'unknown'),
        ],
      );
    }

    const software = snapshot.items.filter((item) => SOFTWARE_KINDS.has(item.kind));
    if (software.length > 0) {
      await client.query(
        `INSERT INTO logiciel (org_id, id, inventaire_id, nom, version, portee, categorie)
         SELECT $1, l.id, $2, l.nom, l.version, 'machine', l.categorie
           FROM unnest($3::uuid[], $4::text[], $5::text[], $6::text[]) AS l(id, nom, version, categorie)`,
        [
          agent.organizationId,
          inventoryId,
          software.map(() => randomUUID()),
          software.map((item) => item.label),
          software.map((item) => item.version ?? null),
          software.map((item) => item.kind),
        ],
      );
    }

    // Le relevé le plus récent donne son nom (sauf nom choisi par l'administrateur, ADR 0016 O2) et son numéro de série.
    const newer = await client.query(
      'SELECT 1 FROM inventaire WHERE org_id = $1 AND installation_id = $2 AND releve_le > $3 LIMIT 1',
      [agent.organizationId, agent.installationId, snapshot.observedAt],
    );
    if ((newer.rowCount ?? 0) === 0) {
      const systemSerial = snapshot.items.find(
        (item) => item.kind === 'system' && item.serial !== undefined,
      )?.serial;
      await client.query(
        `UPDATE bien
            SET nom = CASE WHEN nom_personnalise THEN nom ELSE coalesce(left($3, 160), nom) END,
                serie = coalesce($4, serie), revision = revision + 1
          WHERE org_id = $1 AND id = $2
            AND ((NOT nom_personnalise AND nom IS DISTINCT FROM coalesce(left($3, 160), nom))
                 OR serie IS DISTINCT FROM coalesce($4, serie))`,
        [agent.organizationId, agent.assetId, snapshot.hostName ?? null, systemSerial ?? null],
      );
    }
  }
}

function seriesKey(metric: string, component: string): string {
  return `${metric}\u0000${component}`;
}

/** Repères uniques dans un relevé : un doublon reçoit un suffixe « #2 », « #3 »… (200 caractères au plus). */
function uniqueKeys(keys: string[]): string[] {
  const seen = new Map<string, number>();
  return keys.map((key) => {
    const base = key.slice(0, 190);
    const count = (seen.get(base) ?? 0) + 1;
    seen.set(base, count);
    return count === 1 ? base : `${base}#${count}`;
  });
}

function componentAttributes(item: InventoryItem): Record<string, string> {
  const attributes: Record<string, string> = { ...(item.attributes ?? {}) };
  if (item.manufacturer !== undefined) {
    attributes.manufacturer = item.manufacturer;
  }
  if (item.version !== undefined) {
    attributes.version = item.version;
  }
  if (item.capacityBytes !== undefined) {
    attributes.capacityBytes = item.capacityBytes;
  }
  return attributes;
}
