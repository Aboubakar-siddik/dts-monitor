/** Présence de l'agent vue par le serveur (ADR 0014, P1 et P2). */
export type AgentPresence = 'online' | 'delayed' | 'offline' | 'suspended' | 'shutdown' | 'unknown';

/** Données de présence enregistrées. */
export interface PresenceRecord {
  readonly derniere_vie: Date | null;
  readonly seuil_secondes: string | number | null;
  readonly annonce: string | null;
}

/** Délai de retard par défaut si la présence n'a pas encore de seuil (3 signes de vie de 30 s). */
const DEFAULT_DELAY_SECONDS = 90;

/**
 * État de présence à l'instant donné : une annonce de veille ou d'arrêt prime (elle est effacée au signe de vie
 * suivant) ; sinon « en ligne » jusqu'au seuil (3 cadences), « en retard » jusqu'au double (6 cadences), puis
 * « hors ligne ». Seul un signe de vie authentifié fait avancer la présence ; un lot ancien ne la rétablit pas.
 */
export function presenceOf(record: PresenceRecord, now: Date): AgentPresence {
  if (record.derniere_vie === null) {
    return 'unknown';
  }
  if (record.annonce === 'suspend') {
    return 'suspended';
  }
  if (record.annonce === 'shutdown') {
    return 'shutdown';
  }
  const delay = Number(record.seuil_secondes ?? DEFAULT_DELAY_SECONDS) * 1000;
  const elapsed = now.getTime() - record.derniere_vie.getTime();
  if (elapsed <= delay) {
    return 'online';
  }
  return elapsed <= 2 * delay ? 'delayed' : 'offline';
}
