import 'reflect-metadata';
import { Logger } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import { EdgeModule } from './edge.module';

/** Point d'entrée des traitements différés du serveur local. Squelette : aucun traitement enregistré. */
async function bootstrap(): Promise<void> {
  const context = await NestFactory.createApplicationContext(EdgeModule);
  Logger.log(
    "Processus de traitement démarré : aucun traitement n'est encore enregistré.",
    'Worker',
  );
  await context.close();
}

void bootstrap();
