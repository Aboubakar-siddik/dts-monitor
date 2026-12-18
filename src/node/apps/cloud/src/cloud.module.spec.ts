import { Test } from '@nestjs/testing';
import { describe, expect, it } from 'vitest';
import { CloudModule } from './cloud.module';

describe('CloudModule', () => {
  it('initialise et arrête une application NestJS sans erreur', async () => {
    const moduleRef = await Test.createTestingModule({ imports: [CloudModule] }).compile();
    const app = moduleRef.createNestApplication();

    await app.init();
    expect(app.get(CloudModule)).toBeInstanceOf(CloudModule);
    await app.close();
  });
});
