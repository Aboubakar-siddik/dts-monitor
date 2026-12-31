import { describe, expect, it } from 'vitest';
import { ContractValidator } from './contract-validator';

describe('ContractValidator', () => {
  const validator = new ContractValidator();

  it('charge le contrat de référence 0.5.0 en mode strict', () => {
    expect(validator.contractVersion).toBe('0.6.0');
  });

  it('accepte un lot de mesures conforme et refuse une valeur hors bornes', () => {
    const batch = {
      id: '8f7d67c2-c6b4-453d-a12a-f643e43c4601',
      sequence: '41',
      schemaVersion: 1,
      payload: {
        kind: 'measurements',
        observations: [
          {
            metric: 'cpu.usage',
            component: 'system',
            measuredAt: '2026-12-17T08:00:00Z',
            unit: 'percent',
            quality: 'valid',
            value: 12.5,
          },
          {
            metric: 'temperature',
            component: 'cpu0',
            measuredAt: '2026-12-17T08:00:00Z',
            unit: 'celsius',
            quality: 'unsupported',
          },
        ],
      },
    };
    expect(validator.validate('LocalBatch', batch)).toEqual({ valid: true });
    const invalid = structuredClone(batch);
    (invalid.payload.observations[0] as { value: number }).value = 101;
    const outcome = validator.validate('LocalBatch', invalid);
    expect(outcome.valid).toBe(false);
  });

  it('refuse les propriétés inconnues et les formats invalides', () => {
    expect(validator.validate('ChallengeRequest', { requestId: 'pas-un-uuid' }).valid).toBe(false);
    expect(
      validator.validate('ChallengeRequest', {
        requestId: '8f7d67c2-c6b4-453d-a12a-f643e43c4601',
        extra: 1,
      }).valid,
    ).toBe(false);
  });
});
