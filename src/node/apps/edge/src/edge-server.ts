import 'reflect-metadata';
import { mkdirSync } from 'node:fs';
import { createServer as createHttpServer, type Server as HttpServer } from 'node:http';
import { createServer as createHttpsServer, type Server as HttpsServer } from 'node:https';
import type { AddressInfo } from 'node:net';
import type { INestApplication, LoggerService } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import { ExpressAdapter } from '@nestjs/platform-express';
import express from 'express';
import { ensureAdminToken, ensureEdgeContext } from './bootstrap/edge-context';
import { type Clock, SystemClock } from './common/clock';
import { FailureLimiter } from './common/failure-limiter';
import type { EdgeConfig } from './config/edge-config';
import { ContractValidator } from './contract/contract-validator';
import { Database } from './database/database';
import { type MigrationReport, defaultMigrationsDirectory, migrate } from './database/migrator';
import { EdgeModule } from './edge.module';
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
  const database = new Database(config.database);
  let agentServer: HttpsServer | undefined;
  let adminServer: HttpServer | undefined;
  let app: INestApplication | undefined;
  let timer: NodeJS.Timeout | undefined;
  try {
    const context = await ensureEdgeContext(database, clock.now());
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
    timer = setInterval(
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
    timer.unref();

    const started = app;
    const agentListener = agentServer;
    const adminListener = adminServer;
    return {
      runtime,
      migrations,
      app: started,
      close: async () => {
        clearInterval(timer);
        await Promise.all([closeServer(agentListener), closeServer(adminListener)]);
        await started.close();
        await database.close();
      },
    };
  } catch (error) {
    clearInterval(timer);
    await Promise.all([
      agentServer ? closeServer(agentServer) : undefined,
      adminServer ? closeServer(adminServer) : undefined,
    ]);
    await app?.close().catch(() => undefined);
    await database.close().catch(() => undefined);
    throw error;
  }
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
