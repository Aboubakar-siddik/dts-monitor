import 'reflect-metadata';
import { Logger } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import { CloudModule } from './cloud.module';

/** Point d'entrée HTTP du serveur Cloud. Squelette : aucune route n'est encore exposée. */
async function bootstrap(): Promise<void> {
  const app = await NestFactory.create(CloudModule);
  app.enableShutdownHooks();
  const port = Number(process.env.DTS_MONITOR_CLOUD_PORT ?? 3200);
  await app.listen(port, '127.0.0.1');
  Logger.log(
    `API du serveur Cloud à l'écoute sur 127.0.0.1:${port} (squelette, aucune route).`,
    'Bootstrap',
  );
}

void bootstrap();
