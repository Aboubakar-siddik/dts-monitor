import { createHash } from 'node:crypto';

/**
 * Sérialisation JSON canonique : clés d'objet triées par code UTF-16, aucun espace, nombres au format JSON de
 * JavaScript. Deux contenus égaux produisent toujours la même chaîne, quel que soit l'ordre des propriétés reçu.
 */
export function canonicalJson(value: unknown): string {
  if (value === null || typeof value !== 'object') {
    if (typeof value === 'number' && !Number.isFinite(value)) {
      throw new TypeError('Nombre non fini : non représentable en JSON.');
    }
    const serialized = JSON.stringify(value);
    if (serialized === undefined) {
      throw new TypeError('Valeur non représentable en JSON.');
    }
    return serialized;
  }
  if (Array.isArray(value)) {
    return `[${value.map((item) => canonicalJson(item)).join(',')}]`;
  }
  const entries = Object.entries(value as Record<string, unknown>)
    .filter(([, item]) => item !== undefined)
    .sort(([left], [right]) => (left < right ? -1 : left > right ? 1 : 0));
  return `{${entries.map(([key, item]) => `${JSON.stringify(key)}:${canonicalJson(item)}`).join(',')}}`;
}

/** Empreinte SHA-256 de la forme canonique. */
export function canonicalDigest(value: unknown): Buffer {
  return createHash('sha256').update(canonicalJson(value), 'utf8').digest();
}
