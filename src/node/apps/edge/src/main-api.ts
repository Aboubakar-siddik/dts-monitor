import 'reflect-metadata';
import { Logger } from '@nestjs/common';
import { EdgeConfigError, loadEdgeConfig } from './config/edge-config';
import { MigrationError } from './database/migrator';
import { startEdgeServer } from './edge-server';
import { EDGE_VERSION } from './version';

/**
 * Point d'entrée du serveur local. Configuration : `edge-config.json` du dossier de données (écrit par le gestionnaire
 * graphique) ou variables `DTS_MONITOR_*`. Code de sortie 1 si la configuration, la base ou les ports sont invalides.
 */
async function main(): Promise<void> {
  const logger = new Logger('Edge');
  const config = loadEdgeConfig();
  const server = await startEdgeServer(config);
  const { runtime, migrations } = server;
  if (migrations.applied.length > 0) {
    logger.log(`Migrations appliquées : ${migrations.applied.join(', ')}.`);
  }
  logger.log(`DTS Monitor Edge ${EDGE_VERSION} démarré (schéma ${migrations.currentVersion}).`);
  logger.log(
    `Agents : https://<adresse>:${runtime.ports.agent}/ — adresses ${runtime.pki.coveredNames.ip.join(', ')}.`,
  );
  logger.log(
    `Empreinte de l'autorité locale (à saisir sur les agents) : ${runtime.pki.authorityFingerprint}.`,
  );
  logger.log(
    `Administration locale : http://127.0.0.1:${runtime.ports.admin}/admin/v1/ (jeton dans le dossier de données).`,
  );

  let stopping = false;
  const stop = (signal: string) => {
    if (stopping) {
      return;
    }
    stopping = true;
    logger.log(`Arrêt demandé (${signal}).`);
    server
      .close()
      .then(() => process.exit(0))
      .catch(() => process.exit(1));
  };
  process.on('SIGINT', () => stop('SIGINT'));
  process.on('SIGTERM', () => stop('SIGTERM'));
  process.on('SIGBREAK', () => stop('SIGBREAK'));
  if (process.env.DTS_MONITOR_EDGE_STOP_ON_STDIN_CLOSE === '1') {
    // Service hôte Windows (G3) : la fermeture de l'entrée standard demande un arrêt propre.
    process.stdin.on('end', () => stop('fermeture de l’entrée standard'));
    process.stdin.on('close', () => stop('fermeture de l’entrée standard'));
    process.stdin.resume();
  }
}

main().catch((error: unknown) => {
  const logger = new Logger('Edge');
  if (error instanceof EdgeConfigError || error instanceof MigrationError) {
    logger.error(error.message);
  } else if ((error as { code?: string }).code === 'EADDRINUSE') {
    logger.error(`Port déjà utilisé : ${(error as Error).message}`);
  } else if ((error as { code?: string }).code === '28P01') {
    logger.error('Authentification PostgreSQL refusée : vérifier les comptes de la configuration.');
  } else if ((error as { code?: string }).code === 'ECONNREFUSED') {
    logger.error(
      'PostgreSQL injoignable : vérifier l’hôte, le port et que le service est démarré.',
    );
  } else {
    logger.error(error instanceof Error ? (error.stack ?? error.message) : String(error));
  }
  process.exit(1);
});
