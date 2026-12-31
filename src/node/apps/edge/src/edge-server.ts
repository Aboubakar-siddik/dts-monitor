import 'reflect-metadata';
import { mkdirSync } from 'node:fs';
import { createServer as createHttpServer, type Server as HttpServer } from 'node:http';
import { createServer as createHttpsServer, type Server as HttpsServer } from 'node:https';
import type { AddressInfo } from 'node:net';
import { type INestApplication, Logger, type LoggerService } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import { ExpressAdapter } from '@nestjs/platform-express';
import express from 'express';
import { runEvaluation } from './alerts/evaluation';
import { ensureAdminToken, ensureEdgeContext } from './bootstrap/edge-context';
import { provisionAllOrganizations } from './bootstrap/organization-setup';
import { type Clock, SystemClock } from './common/clock';
import { FailureLimiter } from './common/failure-limiter';
import type { EdgeConfig } from './config/edge-config';
import { ContractValidator } from './contract/contract-validator';
import { Database } from './database/database';
import { type MigrationReport, defaultMigrationsDirectory, migrate } from './database/migrator';
import { EdgeModule } from './edge.module';
import { runAggregation } from './history/aggregation';
import { maintainPartitions } from './history/partitions';
import { configureExpress } from './http/express-pipeline';
import { currentServerNames, type ServerNames } from './pki/network-names';
import { PkiService } from './pki/pki.service';
import type { EdgeRuntime } from './runtime';

/** Options de démarrage (tests : horloge, noms réseau, dossier des migrations). */
export interface EdgeStartOptions {
  readonly clock?: Clock;
  readonly serverNames?: () => ServerNames;
  readonly migrationsDirectory?: string;
  readonly logger?: LoggerService | false;
  /** Intervalle de vérification des adresses réseau (certificat serveur). */
  readonly addressCheckIntervalMs?: number;
  /** Intervalle de maintenance des partitions de l'historique (défaut : 1 h). */
  readonly partitionIntervalMs?: number;
  /** Intervalle du calcul des agrégats (défaut : 5 min ; 0 = désactivé, pour les tests qui l'appellent eux-mêmes). */
  readonly aggregationIntervalMs?: number;
  /** Intervalle de l'évaluation des règles d'alerte (défaut : 60 s ; 0 = désactivé). */
  readonly evaluationIntervalMs?: number;
}

/** Serveur local démarré. */
export interface RunningEdgeServer {
  readonly runtime: EdgeRuntime;
  readonly migrations: MigrationReport;
  readonly app: INestApplication;
  close(): Promise<void>;
}

/**
 * Démarre le serveur local : migrations (rôle propriétaire), contexte par défaut, autorité locale, puis deux points
 * d'écoute partageant la même application : HTTPS des agents (mTLS facultatif à la négociation, vérifié par route)
 * et HTTP d'administration limité à 127.0.0.1.
 */
export async function startEdgeServer(
  config: EdgeConfig,
  options: EdgeStartOptions = {},
): Promise<RunningEdgeServer> {
  const clock = options.clock ?? new SystemClock();
  const names = options.serverNames ?? currentServerNames;
  mkdirSync(config.dataDirectory, { recursive: true });

  const migrations = await migrate(
    config.database,
    options.migrationsDirectory ?? defaultMigrationsDirectory(),
  );
  // Partitions du jour avant toute réception : un lot ne doit jamais trouver la table sans partition.
  await maintainPartitions(config.database, clock.now(), config.history.retentionDays);
  const database = new Database(config.database);
  let agentServer: HttpsServer | undefined;
  let adminServer: HttpServer | undefined;
  let app: INestApplication | undefined;
  const timers: NodeJS.Timeout[] = [];
  const stopTimers = () => {
    for (const timer of timers) {
      clearInterval(timer);
    }
  };
  try {
    const context = await ensureEdgeContext(database, clock.now());
    await provisionAllOrganizations(database, clock.now());
    const pki = await PkiService.open(config.dataDirectory, () => clock.now(), names);
    const runtime: EdgeRuntime = {
      config,
      clock,
      database,
      pki,
      validator: new ContractValidator(),
      context,
      adminToken: ensureAdminToken(config.dataDirectory),
      ports: { agent: -1, admin: -1 },
      enrollmentFailures: new FailureLimiter(5, 60_000),
      startedAt: clock.now(),
    };

    const expressApp = express();
    configureExpress(expressApp, runtime);
    app = await NestFactory.create(EdgeModule.forRoot(runtime), new ExpressAdapter(expressApp), {
      bodyParser: false,
      logger: options.logger === undefined ? undefined : options.logger,
    });
    await app.init();

    const tls = pki.tlsMaterial();
    agentServer = createHttpsServer(
      {
        key: tls.key,
        cert: tls.cert,
        ca: tls.ca,
        requestCert: true,
        rejectUnauthorized: false,
        minVersion: 'TLSv1.2',
      },
      expressApp,
    );
    agentServer.keepAliveTimeout = 30_000;
    agentServer.headersTimeout = 20_000;
    agentServer.requestTimeout = 60_000;
    runtime.ports.agent = await listen(
      agentServer,
      config.agentEndpoint.port,
      config.agentEndpoint.host,
    );

    adminServer = createHttpServer(expressApp);
    adminServer.requestTimeout = 30_000;
    runtime.ports.admin = await listen(adminServer, config.adminEndpoint.port, '127.0.0.1');

    // Nouvelle adresse réseau ou échéance proche : certificat réémis et rechargé sans redémarrage.
    const secureServer = agentServer;
    const addressTimer = setInterval(
      () => {
        void pki
          .ensureServerCertificate(names())
          .then((changed) => {
            if (changed) {
              const material = pki.tlsMaterial();
              secureServer.setSecureContext({
                key: material.key,
                cert: material.cert,
                ca: material.ca,
              });
            }
          })
          .catch(() => undefined);
      },
      options.addressCheckIntervalMs ?? 5 * 60_000,
    );
    timers.push(addressTimer);
    timers.push(
      repeat(
        'partitions',
        () => maintainPartitions(config.database, clock.now(), config.history.retentionDays),
        options.partitionIntervalMs ?? 60 * 60_000,
      ),
    );
    const aggregationInterval = options.aggregationIntervalMs ?? 5 * 60_000;
    if (aggregationInterval > 0) {
      timers.push(repeat('agrégation', () => runAggregation(runtime), aggregationInterval));
    }
    const evaluationInterval = options.evaluationIntervalMs ?? 60_000;
    if (evaluationInterval > 0) {
      timers.push(
        repeat('évaluation des alertes', () => runEvaluation(runtime), evaluationInterval),
      );
    }
    for (const timer of timers) {
      timer.unref();
    }

    const started = app;
    const agentListener = agentServer;
    const adminListener = adminServer;
    return {
      runtime,
      migrations,
      app: started,
      close: async () => {
        stopTimers();
        await Promise.all([closeServer(agentListener), closeServer(adminListener)]);
        await started.close();
        await database.close();
      },
    };
  } catch (error) {
    stopTimers();
    await Promise.all([
      agentServer ? closeServer(agentServer) : undefined,
      adminServer ? closeServer(adminServer) : undefined,
    ]);
    await app?.close().catch(() => undefined);
    await database.close().catch(() => undefined);
    throw error;
  }
}

/** Traitement périodique sans chevauchement : un passage encore en cours fait sauter le suivant. */
function repeat(name: string, task: () => Promise<unknown>, intervalMs: number): NodeJS.Timeout {
  const logger = new Logger('Traitements');
  let running = false;
  return setInterval(() => {
    if (running) {
      return;
    }
    running = true;
    task()
      .catch((error: unknown) => {
        logger.error(`Échec du traitement « ${name} » : ${String(error)}`);
      })
      .finally(() => {
        running = false;
      });
  }, intervalMs);
}

function listen(server: HttpServer | HttpsServer, port: number, host: string): Promise<number> {
  return new Promise((resolve, reject) => {
    const onError = (error: Error) => reject(error);
    server.once('error', onError);
    server.listen(port, host, () => {
      server.off('error', onError);
      resolve((server.address() as AddressInfo).port);
    });
  });
}

function closeServer(server: HttpServer | HttpsServer): Promise<void> {
  return new Promise((resolve) => {
    if (!server.listening) {
      resolve();
      return;
    }
    server.close(() => resolve());
    server.closeAllConnections();
  });
}
