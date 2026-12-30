import { describe, expect, it } from 'vitest';
import {
  CODE_ALPHABET,
  generateInvitationCode,
  invitationDigest,
  normalizeInvitationCode,
} from './invitation-code';
import { agentVersionOf } from './enrollment.service';

describe('codes d’enrôlement', () => {
  it('utilise 32 symboles non ambigus', () => {
    expect(new Set(CODE_ALPHABET).size).toBe(32);
    for (const ambiguous of ['0', '1', 'I', 'O']) {
      expect(CODE_ALPHABET).not.toContain(ambiguous);
    }
  });

  it('génère 16 symboles groupés par quatre, sans répétition observée', () => {
    const codes = new Set<string>();
    for (let index = 0; index < 2_000; index += 1) {
      const code = generateInvitationCode();
      expect(code).toMatch(/^[2-9A-HJ-NP-Z]{4}(-[2-9A-HJ-NP-Z]{4}){3}$/);
      codes.add(code);
    }
    expect(codes.size).toBe(2_000);
  });

  it('normalise la saisie (casse, espaces, tirets) et refuse les symboles hors alphabet', () => {
    expect(normalizeInvitationCode(' k7qm-2xpa 9drt-h4we ')).toBe('K7QM2XPA9DRTH4WE');
    expect(normalizeInvitationCode('K7QM-2XPA-9DRT-H4W0')).toBeNull();
    expect(normalizeInvitationCode('K7QM-2XPA')).toBeNull();
  });

  it('conserve une empreinte SHA-256 de 32 octets du code normalisé', () => {
    expect(invitationDigest('K7QM2XPA9DRTH4WE')).toHaveLength(32);
  });
});

describe('agentVersionOf', () => {
  it('lit la version dans l’en-tête User-Agent de l’agent', () => {
    expect(agentVersionOf('DtsMonitor-Agent/0.4.11')).toBe('0.4.11');
    expect(agentVersionOf('curl/8.0')).toBe('inconnue');
    expect(agentVersionOf(undefined)).toBe('inconnue');
  });
});
