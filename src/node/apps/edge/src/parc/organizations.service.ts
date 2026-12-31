import { randomUUID } from 'node:crypto';
import { Inject, Injectable } from '@nestjs/common';
import { audit } from '../audit/audit';
import { provisionOrganization } from '../bootstrap/organization-setup';
import { toContractDate } from '../common/clock';
import { ProblemException, Problems } from '../common/problem';
import type { Queryable } from '../database/database';
import { EDGE_RUNTIME, type EdgeRuntime } from '../runtime';
import { checkRevision, expirePendingInvitations } from './scope';

/** Organisation au format du contrat (Organization). */
export interface OrganizationBody {
  id: string;
  name: string;
  status: 'active' | 'archived';
  archivedAt?: string;
  siteCount: number;
  revision: number;
}

interface OrganizationRow {
  id: string;
  nom: string;
  statut: 'active' | 'archived';
  archive_le: Date | null;
  revision: string;
  sites: string;
}

const SELECT = `
  SELECT o.id, o.nom, o.statut, o.archive_le, o.revision,
         (SELECT count(*) FROM site s WHERE s.org_id = o.id AND s.archive_le IS NULL) AS sites
    FROM organisation o`;

/**
 * Organisations du serveur local (ADR 0016, O1 et O3) : création avec périmètre, politique et règles par défaut,
 * renommage, archivage (tous les sites archivés au préalable), restauration, suppression d'une organisation jamais
 * utilisée. L'organisation principale du serveur ne peut être ni archivée ni supprimée.
 */
@Injectable()
export class OrganizationsService {
  constructor(@Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime) {}

  async list(): Promise<{ items: OrganizationBody[] }> {
    const rows = await this.runtime.database.query<OrganizationRow>(
      `${SELECT} ORDER BY o.statut, o.nom, o.id`,
    );
    return { items: rows.rows.map(toBody) };
  }

  async create(name: string, traceId: string): Promise<OrganizationBody> {
    const { database, clock } = this.runtime;
    const now = clock.now();
    const id = randomUUID();
    const label = cleanName(name);
    await database.transaction(async (client) => {
      await this.ensureNameFree(client, label, undefined);
      await client.query(
        "INSERT INTO organisation (id, nom, statut, cree_le) VALUES ($1, $2, 'active', $3)",
        [id, label, now],
      );
      await provisionOrganization(client, id, now);
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'organisation creee',
        result: `${id} : ${label}`,
        correlation: traceId,
      });
    });
    return this.read(database, id);
  }

  async rename(
    id: string,
    expected: number,
    name: string,
    traceId: string,
  ): Promise<OrganizationBody> {
    const { database, clock } = this.runtime;
    const now = clock.now();
    const label = cleanName(name);
    await database.transaction(async (client) => {
      const current = await this.lock(client, id);
      checkRevision(current.revision, expected, 'Organisation');
      if (current.nom === label) {
        return;
      }
      await this.ensureNameFree(client, label, id);
      await client.query(
        'UPDATE organisation SET nom = $2, revision = revision + 1 WHERE id = $1',
        [id, label],
      );
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'organisation renommee',
        result: `${id} : ${current.nom} -> ${label}`,
        correlation: traceId,
      });
    });
    return this.read(database, id);
  }

  async archive(id: string, expected: number, traceId: string): Promise<OrganizationBody> {
    const { database, clock, context } = this.runtime;
    const now = clock.now();
    if (id === context.organizationId) {
      throw Problems.conflict(
        'ORGANIZATION_PRIMARY',
        "L'organisation principale du serveur ne peut pas être archivée.",
      );
    }
    await database.transaction(async (client) => {
      const current = await this.lock(client, id);
      checkRevision(current.revision, expected, 'Organisation');
      if (current.statut === 'archived') {
        return;
      }
      const sites = await client.query(
        'SELECT 1 FROM site WHERE org_id = $1 AND archive_le IS NULL LIMIT 1',
        [id],
      );
      if ((sites.rowCount ?? 0) > 0) {
        throw Problems.conflict(
          'ORGANIZATION_NOT_EMPTY',
          "Archivez d'abord tous les sites de l'organisation.",
        );
      }
      await client.query(
        "UPDATE organisation SET statut = 'archived', archive_le = $2, revision = revision + 1 WHERE id = $1",
        [id, now],
      );
      await expirePendingInvitations(client, id, 'all', now);
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'organisation archivee',
        result: `${id} : ${current.nom}`,
        correlation: traceId,
      });
    });
    return this.read(database, id);
  }

  async restore(id: string, expected: number, traceId: string): Promise<OrganizationBody> {
    const { database, clock } = this.runtime;
    const now = clock.now();
    await database.transaction(async (client) => {
      const current = await this.lock(client, id);
      checkRevision(current.revision, expected, 'Organisation');
      if (current.statut === 'active') {
        return;
      }
      await client.query(
        "UPDATE organisation SET statut = 'active', archive_le = NULL, revision = revision + 1 WHERE id = $1",
        [id],
      );
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'organisation restauree',
        result: `${id} : ${current.nom}`,
        correlation: traceId,
      });
    });
    return this.read(database, id);
  }

  /** Suppression réelle d'une organisation qui n'a jamais eu de site ni de poste (O3). */
  async remove(id: string, expected: number, traceId: string): Promise<void> {
    const { database, clock, context } = this.runtime;
    const now = clock.now();
    if (id === context.organizationId) {
      throw Problems.conflict(
        'ORGANIZATION_PRIMARY',
        "L'organisation principale du serveur ne peut pas être supprimée.",
      );
    }
    await database.transaction(async (client) => {
      const current = await this.lock(client, id);
      checkRevision(current.revision, expected, 'Organisation');
      const used = await client.query(
        `SELECT 1 WHERE EXISTS (SELECT 1 FROM site WHERE org_id = $1)
                     OR EXISTS (SELECT 1 FROM bien WHERE org_id = $1)`,
        [id],
      );
      if ((used.rowCount ?? 0) > 0) {
        throw Problems.conflict(
          'ORGANIZATION_IN_USE',
          'Cette organisation a déjà servi : archivez-la plutôt que de la supprimer.',
        );
      }
      for (const table of ['regle', 'politique', 'etat_traitement', 'perimetre']) {
        await client.query(`DELETE FROM ${table} WHERE org_id = $1`, [id]);
      }
      await client.query('DELETE FROM organisation WHERE id = $1', [id]);
      await audit(client, {
        at: now,
        category: 'administration',
        action: 'organisation supprimee',
        result: `${id} : ${current.nom}`,
        correlation: traceId,
      });
    });
  }

  async read(client: Queryable, id: string): Promise<OrganizationBody> {
    const row = (await client.query<OrganizationRow>(`${SELECT} WHERE o.id = $1`, [id])).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'ORGANIZATION_UNKNOWN', 'Organisation inconnue');
    }
    return toBody(row);
  }

  private async lock(
    client: Queryable,
    id: string,
  ): Promise<{ nom: string; statut: string; revision: string }> {
    const row = (
      await client.query<{ nom: string; statut: string; revision: string }>(
        'SELECT nom, statut, revision FROM organisation WHERE id = $1 FOR UPDATE',
        [id],
      )
    ).rows[0];
    if (row === undefined) {
      throw new ProblemException(404, 'ORGANIZATION_UNKNOWN', 'Organisation inconnue');
    }
    return row;
  }

  private async ensureNameFree(client: Queryable, name: string, except: string | undefined) {
    const taken = await client.query(
      'SELECT 1 FROM organisation WHERE lower(nom) = lower($1) AND ($2::uuid IS NULL OR id <> $2)',
      [name, except ?? null],
    );
    if ((taken.rowCount ?? 0) > 0) {
      throw Problems.conflict('ORGANIZATION_NAME_TAKEN', 'Une organisation porte déjà ce nom.');
    }
  }
}

function cleanName(name: string): string {
  const label = name.trim().replace(/\s+/g, ' ');
  if (label.length === 0 || label.length > 120) {
    throw Problems.invalidRequest('Le nom doit contenir de 1 à 120 caractères.');
  }
  return label;
}

function toBody(row: OrganizationRow): OrganizationBody {
  const body: OrganizationBody = {
    id: row.id,
    name: row.nom,
    status: row.statut,
    siteCount: Number(row.sites),
    revision: Number(row.revision),
  };
  if (row.archive_le !== null) {
    body.archivedAt = toContractDate(row.archive_le);
  }
  return body;
}
