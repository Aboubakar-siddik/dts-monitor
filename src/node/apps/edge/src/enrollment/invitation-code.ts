import { createHash, randomBytes } from 'node:crypto';

/** Alphabet sans caractères ambigus (ni 0, 1, I, O) : 32 symboles, 5 bits chacun. */
export const CODE_ALPHABET = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';

/** Durée de validité d'un code d'enrôlement (E5-5). */
export const INVITATION_LIFETIME_MS = 15 * 60_000;

/** Crée un code de 16 symboles (80 bits) groupés par quatre : `K7QM-2XPA-9DRT-H4WE`. */
export function generateInvitationCode(): string {
  const bytes = randomBytes(10);
  let bits = 0n;
  for (const byte of bytes) {
    bits = (bits << 8n) | BigInt(byte);
  }
  let symbols = '';
  for (let index = 15; index >= 0; index -= 1) {
    symbols += CODE_ALPHABET[Number((bits >> BigInt(index * 5)) & 31n)];
  }
  return symbols.match(/.{4}/g)?.join('-') ?? symbols;
}

/**
 * Normalise un code saisi : majuscules, sans espaces ni tirets. Retourne `null` si le texte ne peut pas être un code
 * (longueur ou symbole hors alphabet).
 */
export function normalizeInvitationCode(text: string): string | null {
  const compact = text.toUpperCase().replace(/[\s-]/g, '');
  if (compact.length !== 16) {
    return null;
  }
  for (const symbol of compact) {
    if (!CODE_ALPHABET.includes(symbol)) {
      return null;
    }
  }
  return compact;
}

/** Empreinte conservée en base : SHA-256 du code normalisé (le code lui-même n'est jamais conservé). */
export function invitationDigest(normalized: string): Buffer {
  return createHash('sha256').update(normalized, 'utf8').digest();
}
