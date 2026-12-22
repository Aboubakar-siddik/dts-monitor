/**
 * Limite les échecs par clé (adresse IP) sur une fenêtre glissante : au-delà de `maxFailures` échecs pendant
 * `windowMs`, les tentatives sont refusées jusqu'à ce que le plus ancien échec sorte de la fenêtre.
 * Conservé en mémoire : remis à zéro au redémarrage du serveur (limite assumée de la tranche minimale).
 */
export class FailureLimiter {
  private readonly failures = new Map<string, number[]>();

  constructor(
    private readonly maxFailures: number,
    private readonly windowMs: number,
    private readonly maxKeys = 10_000,
  ) {}

  /** Délai d'attente restant en secondes, ou 0 si une tentative est permise. */
  retryAfterSeconds(key: string, nowMs: number): number {
    const recent = this.prune(key, nowMs);
    if (recent.length < this.maxFailures) {
      return 0;
    }
    const oldest = recent[recent.length - this.maxFailures] ?? nowMs;
    return Math.max(1, Math.ceil((oldest + this.windowMs - nowMs) / 1000));
  }

  /** Enregistre un échec. */
  recordFailure(key: string, nowMs: number): void {
    const recent = this.prune(key, nowMs);
    recent.push(nowMs);
    this.failures.set(key, recent);
    if (this.failures.size > this.maxKeys) {
      this.evict(nowMs);
    }
  }

  private prune(key: string, nowMs: number): number[] {
    const recent = (this.failures.get(key) ?? []).filter((at) => nowMs - at < this.windowMs);
    if (recent.length === 0) {
      this.failures.delete(key);
    } else {
      this.failures.set(key, recent);
    }
    return recent;
  }

  private evict(nowMs: number): void {
    for (const key of [...this.failures.keys()]) {
      this.prune(key, nowMs);
    }
    // Protection mémoire : si trop d'adresses restent actives, les plus anciennes entrées sont retirées.
    while (this.failures.size > this.maxKeys) {
      const first = this.failures.keys().next().value;
      if (first === undefined) {
        break;
      }
      this.failures.delete(first);
    }
  }
}
