import { randomBytes, randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { audit } from '../audit/audit';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import { SqlState, hasSqlState, type Queryable } from '../database/database';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import { event } from './assets.service';
import { type OrganizationScope, requireActive } from './scope';

/** Alphabet base 32 de Crockford (sans I, L, O, U) : lisible et sans confusion à la saisie. */
const CROCKFORD = '0123456789ABCDEFGHJKMNPQRSTVWXYZ';

/** Référence QR opaque : « DTSM- » suivi de 16 caractères, soit 80 bits aléatoires (ADR 0016, O7). */
export function generateLabelReference(): string {
  const bytes = randomBytes(10);
  let bits = 0;
  let value = 0;
  let output = '';
  for (const byte of bytes) {
    value = (value << 8) | byte;
    bits += 8;
    while (bits >= 5) {
      output += CROCKFORD[(value >>> (bits - 5)) & 31];
      bits -= 5;
    }
  }
  return `DTSM-${output}`;
}

/** Référence saisie ou scannée, normalisée (majuscules, confusions courantes corrigées) ; `null` si invalide. */
export function normalizeLabelReference(input: string): string | null {
  const compact = input.trim().toUpperCase().replace(/\s+/g, '');
  const match = /^DTSM-?([0-9A-Z]{16})$/.exec(compact);
  if (match === null) {
    return null;
  }
  const body = (match[1] ?? '').replace(/O/g, '0').replace(/[IL]/g, '1');
  return /^[0-9A-HJKMNP-TV-Z]{16}$/.test(body) ? `DTSM-${body}` : null;
}

/** Étiquette au format du contrat (QrReference), avec les textes imprimés sous le QR. */
export interface QrReferenceBody {
  reference: string;
  assetId: string;
  issuedAt: string;
  assetNumber: string;
  assetName: string;
  organizationName: string;
}

/**
 * Étiquettes QR (ADR 0016, O7) : une seule référence active par poste ; « imprimer à nouveau » relit la référence
 * en cours, « remplacer » en émet une nouvelle et révoque l'ancienne. La référence ne donne aucun accès : elle se
 * résout uniquement par l'API d'administration du serveur.
 */
@Injectable()
export class LabelsService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async current(scope: OrganizationScope, assetId: string): Promise<QrReferenceBody> {
    const row = (
      await this.runtime.database.query<{
        reference: string;
        emise_le: Date;
        numero: string;
        nom: string;
      }>(
        `SELECT e.reference, e.emise_le, b.numero, b.nom
           FROM etiquette e JOIN bien b ON b.org_id = e.org_id AND b.id = e.bien_id
          WHERE e.org_id = $1 AND e.bien_id = $2 AND e.revoquee_le IS NULL`,
        [scope.id, assetId],
      )
    ).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'LABEL_NONE', 'Aucune étiquette QR émise pour ce poste');
    }
    return {
      reference: row.reference,
      assetId,
      issuedAt: toContractDate(row.emise_le),
      assetNumber: row.numero,
      assetName: row.nom,
      organizationName: scope.name,
    };
  }

  /** Émet une étiquette ; une étiquette active existante est révoquée (remplacement). */
  async issue(
    scope: OrganizationScope,
    assetId: string,
    traceId: string,
  ): Promise<QrReferenceBody> {
    requireActive(scope);
    const { database, clock } = this.runtime;
    const now = clock.now();
    for (let attempt = 0; attempt < 3; attempt += 1) {
      const reference = generateLabelReference();
      try {
        await database.transaction(async (client) => {
          await this.issueWith(client, scope, assetId, reference, now, traceId);
        });
        return this.current(scope, assetId);
      } catch (error) {
        // Collision de référence (80 bits aléatoires : improbable) : nouvelle tentative.
        if (!hasSqlState(error, SqlState.uniqueViolation)) {
          throw error;
        }
      }
    }
    throw new Error('Impossible d’émettre une référence QR unique.');
  }

  /** Résolution d'une référence scannée (LabelResolution) ; sans organisation, recherche sur tout le serveur. */
  async lookup(scope: OrganizationScope | undefined, input: string) {
    const reference = normalizeLabelReference(input);
    if (reference === null) {
      throw Problems.invalidRequest(
        'Référence QR non reconnue (format DTSM- suivi de 16 caractères).',
      );
    }
    const row = (
      await this.runtime.database.query<{
        org_id: string;
        bien_id: string;
        numero: string;
        revoquee_le: Date | null;
      }>(
        `SELECT e.org_id, e.bien_id, b.numero, e.revoquee_le
           FROM etiquette e JOIN bien b ON b.org_id = e.org_id AND b.id = e.bien_id
          WHERE e.reference = $1 AND ($2::uuid IS NULL OR e.org_id = $2)`,
        [reference, scope?.id ?? null],
      )
    ).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'LABEL_UNKNOWN', 'Étiquette inconnue sur ce serveur');
    }
    const body: Record<string, unknown> = {
      reference,
      status: row.revoquee_le === null ? 'active' : 'revoked',
      assetId: row.bien_id,
      assetNumber: row.numero,
      organizationId: row.org_id,
    };
    if (row.revoquee_le !== null) {
      body.revokedAt = toContractDate(row.revoquee_le);
    }
    return body;
  }

  private async issueWith(
    client: Queryable,
    scope: OrganizationScope,
    assetId: string,
    reference: string,
    now: Date,
    traceId: string,
  ): Promise<void> {
    const asset = (
      await client.query<{ numero: string; cycle: string }>(
        'SELECT numero, cycle FROM bien WHERE org_id = $1 AND id = $2 FOR UPDATE',
        [scope.id, assetId],
      )
    ).rows[0];
    if (asset === undefined) {
      throw new ProblemException(404, 'ASSET_UNKNOWN', 'Poste inconnu');
    }
    if (asset.cycle === 'retired') {
      throw Problems.conflict('ASSET_RETIRED', 'Un poste réformé ne reçoit plus d’étiquette.');
    }
    const previous = (
      await client.query<{ reference: string }>(
        `UPDATE etiquette SET revoquee_le = $3
          WHERE org_id = $1 AND bien_id = $2 AND revoquee_le IS NULL
          RETURNING reference`,
        [scope.id, assetId, now],
      )
    ).rows[0];
    await client.query(
      'INSERT INTO etiquette (org_id, id, bien_id, reference, emise_le) VALUES ($1, $2, $3, $4, $5)',
      [scope.id, randomUUID(), assetId, reference, now],
    );
    if (previous === undefined) {
      await event(client, scope.id, assetId, now, 'labelIssued', { reference }, null);
    } else {
      await event(
        client,
        scope.id,
        assetId,
        now,
        'labelReplaced',
        { from: previous.reference, to: reference, reference },
        null,
      );
    }
    await audit(client, {
      at: now,
      category: 'administration',
      action: previous === undefined ? 'etiquette qr emise' : 'etiquette qr remplacee',
      result: `${asset.numero} : ${reference}`,
      correlation: traceId,
    });
  }
}
