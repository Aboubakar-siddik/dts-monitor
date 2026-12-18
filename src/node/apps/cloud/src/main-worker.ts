import 'reflect-metadata';
import { Logger } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import { CloudModule } from './cloud.module';

/** Point d'entrée des traitements différés du serveur Cloud. Squelette : aucun traitement enregistré. */
async function bootstrap(): Promise<void> {
  const context = await NestFactory.createApplicationContext(CloudModule);
  Logger.log(
    "Processus de traitement démarré : aucun traitement n'est encore enregistré.",
    'Worker',
  );
  await context.close();
}

void bootstrap();
