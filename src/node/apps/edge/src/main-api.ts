import 'reflect-metadata';
import { Logger } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import { EdgeModule } from './edge.module';

/** Point d'entrée HTTP du serveur local. Squelette : aucune route n'est encore exposée. */
async function bootstrap(): Promise<void> {
  const app = await NestFactory.create(EdgeModule);
  app.enableShutdownHooks();
  const port = Number(process.env.PC_SENTINEL_EDGE_PORT ?? 3100);
  await app.listen(port, '127.0.0.1');
  Logger.log(
    `API du serveur local à l'écoute sur 127.0.0.1:${port} (squelette, aucune route).`,
    'Bootstrap',
  );
}

void bootstrap();
