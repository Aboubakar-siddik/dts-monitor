import { Test } from '@nestjs/testing';
import { describe, expect, it } from 'vitest';
import { EdgeModule } from './edge.module';

describe('EdgeModule', () => {
  it('initialise et arrête une application NestJS sans erreur', async () => {
    const moduleRef = await Test.createTestingModule({ imports: [EdgeModule] }).compile();
    const app = moduleRef.createNestApplication();

    await app.init();
    expect(app.get(EdgeModule)).toBeInstanceOf(EdgeModule);
    await app.close();
  });
});
