import { randomUUID } from 'node:crypto';
import { isIP } from 'node:net';
import { Inject, Injectable } from '@nestjs/common';
import { toContractDate } from '../common/clock';
import { Problems } from '../common/problem';
import type { Queryable } from '../database/database';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';

/** Motifs de refus (contrat 0.6.0, Refusal). */
export type RefusalReason =
  | 'codeUnknown'
  | 'codeExpired'
  | 'codeUsed'
  | 'tooManyAttempts'
  | 'invalidRequest'
  | 'unknownAuthority'
  | 'certificateRevoked'
  | 'certificateExpired'
  | 'assetRetired';

/** Tentative refusée à inscrire. */
export interface RefusalInput {
  readonly kind: 'enrollment' | 'connection';
  readonly reason: RefusalReason;
  readonly address: string;
  readonly machine?: string;
}

/** Conservation du journal des agents inconnus (ADR 0016, O10). */
export const REFUSAL_RETENTION_MS = 30 * 86_400_000;

/** Adresse IP normalisée (« ::ffff:192.168.1.5 » → « 192.168.1.5 ») ; « 0.0.0.0 » si elle est illisible. */
export function normalizeAddress(address: string): string {
  const trimmed = address.trim();
  const mapped = /^::ffff:(\d{1,3}(?:\.\d{1,3}){3})$/i.exec(trimmed);
  const candidate = mapped?.[1] ?? trimmed;
  return isIP(candidate) === 0 ? '0.0.0.0' : candidate;
}

/**
 * Inscrit une tentative refusée, regroupée par nature, motif, adresse et nom annoncé : un agent qui réessaie toutes
 * les 30 secondes incrémente un compteur au lieu de remplir la base. Aucun secret n'est conservé.
 */
export async function recordRefusal(
  runtime: Pick<EdgeRuntime, 'database' | 'clock'>,
  input: RefusalInput,
): Promise<void> {
  const now = runtime.clock.now();
  const machine = input.machine?.trim().slice(0, 64);
  await runtime.database.query(
    `INSERT INTO refus (id, nature, motif, adresse, machine, premier_le, dernier_le, nombre)
     VALUES ($1, $2, $3, $4::inet, $5, $6, $6, 1)
     ON CONFLICT (nature, motif, adresse, coalesce(machine, ''))
     DO UPDATE SET dernier_le = GREATEST(refus.dernier_le, EXCLUDED.dernier_le), nombre = refus.nombre + 1`,
    [
      randomUUID(),
      input.kind,
      input.reason,
      normalizeAddress(input.address),
      machine === undefined || machine.length === 0 ? null : machine,
      now,
    ],
  );
}

/** Supprime les tentatives dont la dernière date de plus de 30 jours. */
export async function purgeRefusals(client: Queryable, now: Date): Promise<number> {
  const result = await client.query('DELETE FROM refus WHERE dernier_le < $1', [
    new Date(now.getTime() - REFUSAL_RETENTION_MS),
  ]);
  return result.rowCount ?? 0;
}

interface RefusalRow {
  id: string;
  nature: 'enrollment' | 'connection';
  motif: RefusalReason;
  adresse: string;
  machine: string | null;
  premier_le: Date;
  dernier_le: Date;
  nombre: string;
}

/** Journal des agents inconnus (API d'administration locale). */
@Injectable()
export class RefusalsService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  /** Tentatives de la plus récente à la plus ancienne (RefusalPage), pages de 200 au plus. */
  async list(query: Record<string, unknown>) {
    const limit = query.limit === undefined ? 200 : Number(query.limit);
    if (!Number.isInteger(limit) || limit < 1 || limit > 200) {
      throw Problems.invalidRequest('limit doit être compris entre 1 et 200.');
    }
    const after = decodeCursor(query.cursor);
    const rows = await this.runtime.database.query<RefusalRow>(
      `SELECT id, nature, motif, host(adresse) AS adresse, machine, premier_le, dernier_le, nombre
         FROM refus
        WHERE ($1::timestamptz IS NULL OR (dernier_le, id) < ($1, $2::uuid))
        ORDER BY dernier_le DESC, id DESC
        LIMIT $3`,
      [after?.at ?? null, after?.id ?? null, limit + 1],
    );
    const page = rows.rows.slice(0, limit);
    const items = page.map((row) => {
      const item: Record<string, unknown> = {
        id: row.id,
        kind: row.nature,
        reason: row.motif,
        address: row.adresse,
        firstAt: toContractDate(row.premier_le),
        lastAt: toContractDate(row.dernier_le),
        count: Number(row.nombre),
      };
      if (row.machine !== null) {
        item.machine = row.machine;
      }
      return item;
    });
    const last = page[page.length - 1];
    return rows.rows.length > limit && last !== undefined
      ? { items, nextCursor: encodeCursor(last.dernier_le, last.id) }
      : { items };
  }
}

function encodeCursor(at: Date, id: string): string {
  return Buffer.from(JSON.stringify([at.toISOString(), id]), 'utf8').toString('base64url');
}

function decodeCursor(cursor: unknown): { at: Date; id: string } | undefined {
  if (cursor === undefined) {
    return undefined;
  }
  try {
    if (typeof cursor !== 'string' || cursor.length > 512) {
      throw new Error('curseur');
    }
    const [at, id] = JSON.parse(Buffer.from(cursor, 'base64url').toString('utf8')) as [
      string,
      string,
    ];
    if (typeof at !== 'string' || Number.isNaN(Date.parse(at)) || typeof id !== 'string') {
      throw new Error('curseur');
    }
    return { at: new Date(at), id };
  } catch {
    throw Problems.invalidRequest('cursor invalide.');
  }
}
