import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, describe, expect, it } from 'vitest';
import { CONFIG_FILE_NAME, EdgeConfigError, loadEdgeConfig } from './edge-config';

describe('loadEdgeConfig', () => {
  const directories: string[] = [];
  afterEach(() => {
    for (const directory of directories.splice(0)) {
      rmSync(directory, { recursive: true, force: true });
    }
  });

  function dataDirectory(content?: unknown): string {
    const directory = mkdtempSync(join(tmpdir(), 'dts-edge-config-'));
    directories.push(directory);
    if (content !== undefined) {
      writeFileSync(
        join(directory, CONFIG_FILE_NAME),
        typeof content === 'string' ? content : JSON.stringify(content),
      );
    }
    return directory;
  }

  it('lit le fichier du dossier de données et applique les valeurs par défaut', () => {
    const directory = dataDirectory({
      database: { name: 'dts_monitor', owner: { password: 'o' }, app: { password: 'a' } },
    });
    const config = loadEdgeConfig({ DTS_MONITOR_EDGE_DATA_DIR: directory });
    expect(config.database).toMatchObject({
      host: '127.0.0.1',
      port: 5432,
      name: 'dts_monitor',
      schema: 'edge',
      owner: { user: 'dts_monitor_owner', password: 'o' },
      app: { user: 'dts_monitor_app', password: 'a' },
    });
    expect(config.agentEndpoint).toEqual({ host: '0.0.0.0', port: 8443 });
    expect(config.adminEndpoint).toEqual({ port: 8444 });
    expect(config.history).toEqual({ retentionDays: 30 });
  });

  it('conservation des mesures : fichier, variable d’environnement, bornes 7 à 30 jours', () => {
    const base = { name: 'dts_monitor', owner: { password: 'o' }, app: { password: 'a' } };
    const fromFile = loadEdgeConfig({
      DTS_MONITOR_EDGE_DATA_DIR: dataDirectory({ database: base, retentionDays: 14 }),
    });
    expect(fromFile.history.retentionDays).toBe(14);
    const fromEnv = loadEdgeConfig({
      DTS_MONITOR_EDGE_DATA_DIR: dataDirectory({ database: base, retentionDays: 14 }),
      DTS_MONITOR_EDGE_RETENTION_DAYS: '7',
    });
    expect(fromEnv.history.retentionDays).toBe(7);
    for (const invalid of [6, 31, 10.5, '30j']) {
      expect(() =>
        loadEdgeConfig({
          DTS_MONITOR_EDGE_DATA_DIR: dataDirectory({ database: base, retentionDays: invalid }),
        }),
      ).toThrow(/conservation des mesures/);
    }
  });

  it('laisse les variables d’environnement remplacer le fichier', () => {
    const directory = dataDirectory({
      database: { name: 'dts_monitor', owner: { password: 'o' }, app: { password: 'a' } },
    });
    const config = loadEdgeConfig({
      DTS_MONITOR_EDGE_DATA_DIR: directory,
      DTS_MONITOR_DB_PORT: '15432',
      DTS_MONITOR_EDGE_AGENT_PORT: '9443',
      DTS_MONITOR_DB_APP_PASSWORD: 'autre',
    });
    expect(config.database.port).toBe(15432);
    expect(config.database.app.password).toBe('autre');
    expect(config.agentEndpoint.port).toBe(9443);
  });

  it('refuse une configuration incomplète ou invalide avec un message sans secret', () => {
    expect(() => loadEdgeConfig({ DTS_MONITOR_EDGE_DATA_DIR: dataDirectory() })).toThrow(
      EdgeConfigError,
    );
    expect(() =>
      loadEdgeConfig({ DTS_MONITOR_EDGE_DATA_DIR: dataDirectory('{ invalide') }),
    ).toThrow(/n'est pas un JSON valide/);
    const directory = dataDirectory({
      database: { name: 'Base-Invalide', owner: { password: 'o' }, app: { password: 'a' } },
    });
    expect(() => loadEdgeConfig({ DTS_MONITOR_EDGE_DATA_DIR: directory })).toThrow(
      /nom de la base/,
    );
    expect(() =>
      loadEdgeConfig({
        DTS_MONITOR_EDGE_DATA_DIR: dataDirectory({
          database: { name: 'b', owner: { password: 'o' }, app: { password: 'a' } },
        }),
        DTS_MONITOR_EDGE_AGENT_PORT: '70000',
      }),
    ).toThrow(/port des agents/);
  });
});
