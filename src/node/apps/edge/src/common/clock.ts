/** Horloge injectable : tout calcul de date passe par elle pour rester testable. */
export abstract class Clock {
  abstract now(): Date;
}

/** Horloge système. */
export class SystemClock extends Clock {
  now(): Date {
    return new Date();
  }
}

/** Date au format du contrat : UTC, suffixe « Z », sans millisecondes superflues. */
export function toContractDate(date: Date): string {
  return date.toISOString();
}
