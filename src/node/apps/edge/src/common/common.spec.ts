import { describe, expect, it } from 'vitest';
import { canonicalDigest, canonicalJson } from './canonical-json';
import { FailureLimiter } from './failure-limiter';
import { problemBody } from './problem';

describe('canonicalJson', () => {
  it('trie les clés à tous les niveaux et ignore les valeurs indéfinies', () => {
    expect(canonicalJson({ b: 1, a: { d: [true, null, 'x'], c: 2 }, z: undefined })).toBe(
      '{"a":{"c":2,"d":[true,null,"x"]},"b":1}',
    );
  });

  it('produit la même empreinte pour un même contenu dans un ordre différent', () => {
    const left = canonicalDigest({
      sequence: '1',
      payload: { kind: 'measurements', observations: [{ a: 1, b: 2 }] },
    });
    const right = canonicalDigest({
      payload: { observations: [{ b: 2, a: 1 }], kind: 'measurements' },
      sequence: '1',
    });
    expect(left.equals(right)).toBe(true);
  });

  it('distingue un contenu modifié', () => {
    expect(canonicalDigest({ value: 1 }).equals(canonicalDigest({ value: 2 }))).toBe(false);
  });

  it('refuse un nombre non fini', () => {
    expect(() => canonicalJson({ value: Number.NaN })).toThrow(TypeError);
  });
});

describe('FailureLimiter', () => {
  it('bloque après cinq échecs dans la minute puis libère quand le plus ancien sort de la fenêtre', () => {
    const limiter = new FailureLimiter(5, 60_000);
    for (let index = 0; index < 5; index += 1) {
      expect(limiter.retryAfterSeconds('10.0.0.1', 1_000 * index)).toBe(0);
      limiter.recordFailure('10.0.0.1', 1_000 * index);
    }
    expect(limiter.retryAfterSeconds('10.0.0.1', 5_000)).toBe(55);
    expect(limiter.retryAfterSeconds('10.0.0.2', 5_000)).toBe(0);
    expect(limiter.retryAfterSeconds('10.0.0.1', 60_001)).toBe(0);
  });

  it('borne la mémoire utilisée', () => {
    const limiter = new FailureLimiter(5, 60_000, 3);
    for (let index = 0; index < 10; index += 1) {
      limiter.recordFailure(`10.0.0.${index}`, 0);
    }
    expect(limiter.retryAfterSeconds('10.0.0.9', 0)).toBe(0);
  });
});

describe('problemBody', () => {
  it('respecte les longueurs du contrat et dérive le type du code', () => {
    const body = problemBody(
      401,
      'AGENT_REVOKED',
      'x'.repeat(200),
      '00000000-0000-4000-8000-000000000000',
      'd'.repeat(300),
    );
    expect(body.type).toBe('https://pc-sentinel.local/problems/agent-revoked');
    expect(body.title).toHaveLength(120);
    expect(body.detail).toHaveLength(240);
  });
});
