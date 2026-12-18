using PcSentinel.Agent.Domain.Batches;

namespace PcSentinel.Agent.Domain.Delivery;

/// <summary>État de livraison d'un lot.</summary>
public enum DeliveryState
{
    /// <summary>En attente d'envoi ou de nouvel envoi.</summary>
    Pending,

    /// <summary>Confirmé par le serveur : le lot peut être retiré de la file.</summary>
    Confirmed,

    /// <summary>Refusé ou en conflit : isolé et conservé pour diagnostic, jamais considéré comme livré.</summary>
    Quarantined,
}

/// <summary>
/// Suivi de la livraison d'un lot. Un lot n'est retirable qu'après confirmation explicite du serveur ;
/// une absence de résultat ou une demande de nouvel envoi le maintient en attente.
/// </summary>
public sealed class BatchDelivery
{
    /// <summary>Crée le suivi d'un lot nouvellement mis en file.</summary>
    /// <param name="batchId">Identifiant du lot.</param>
    /// <param name="sequence">Séquence du lot.</param>
    /// <param name="queuedAt">Date de mise en file en UTC ; le lot est immédiatement éligible à l'envoi.</param>
    public BatchDelivery(BatchId batchId, long sequence, DateTimeOffset queuedAt)
        : this(batchId, sequence, queuedAt, DeliveryState.Pending, 0, queuedAt, null)
    {
    }

    private BatchDelivery(BatchId batchId, long sequence, DateTimeOffset queuedAt, DeliveryState state, int attempts, DateTimeOffset nextAttemptAt, string? lastCode)
    {
        if (!batchId.IsDefined)
        {
            throw new ArgumentException("L'identifiant du lot doit être défini.", nameof(batchId));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1L);
        ArgumentOutOfRangeException.ThrowIfNegative(attempts);
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "État de livraison inconnu.");
        }

        BatchId = batchId;
        Sequence = sequence;
        QueuedAt = EnsureUtc(queuedAt, nameof(queuedAt));
        State = state;
        Attempts = attempts;
        NextAttemptAt = EnsureUtc(nextAttemptAt, nameof(nextAttemptAt));
        LastCode = lastCode;
    }

    /// <summary>Identifiant du lot.</summary>
    public BatchId BatchId { get; }

    /// <summary>Séquence du lot.</summary>
    public long Sequence { get; }

    /// <summary>Date de mise en file.</summary>
    public DateTimeOffset QueuedAt { get; }

    /// <summary>État de livraison.</summary>
    public DeliveryState State { get; private set; }

    /// <summary>Nombre de tentatives d'envoi ayant produit un résultat ou une absence de résultat.</summary>
    public int Attempts { get; private set; }

    /// <summary>Date à partir de laquelle un nouvel envoi est autorisé.</summary>
    public DateTimeOffset NextAttemptAt { get; private set; }

    /// <summary>Dernier code fourni par le serveur.</summary>
    public string? LastCode { get; private set; }

    /// <summary>Le lot peut être retiré de la file locale (confirmation durable du serveur reçue).</summary>
    public bool CanBeRemoved => State == DeliveryState.Confirmed;

    /// <summary>Reconstitue un suivi depuis le stockage local.</summary>
    /// <param name="batchId">Identifiant du lot.</param>
    /// <param name="sequence">Séquence du lot.</param>
    /// <param name="queuedAt">Date de mise en file.</param>
    /// <param name="state">État enregistré.</param>
    /// <param name="attempts">Nombre de tentatives enregistré.</param>
    /// <param name="nextAttemptAt">Prochaine date d'envoi autorisée.</param>
    /// <param name="lastCode">Dernier code reçu.</param>
    /// <returns>Suivi reconstitué.</returns>
    public static BatchDelivery Restore(BatchId batchId, long sequence, DateTimeOffset queuedAt, DeliveryState state, int attempts, DateTimeOffset nextAttemptAt, string? lastCode)
    {
        if (nextAttemptAt < queuedAt)
        {
            throw new ArgumentException("La prochaine tentative ne peut pas précéder la mise en file.", nameof(nextAttemptAt));
        }

        return new BatchDelivery(batchId, sequence, queuedAt, state, attempts, nextAttemptAt, lastCode);
    }

    /// <summary>Indique si le lot doit être envoyé à cet instant.</summary>
    /// <param name="now">Instant courant en UTC.</param>
    /// <returns><see langword="true"/> si le lot est en attente et que son délai est écoulé.</returns>
    public bool IsDue(DateTimeOffset now) => State == DeliveryState.Pending && now >= NextAttemptAt;

    /// <summary>Applique le résultat d'une tentative d'envoi.</summary>
    /// <param name="outcome">Résultat obtenu pour ce lot.</param>
    /// <param name="now">Instant du résultat en UTC.</param>
    /// <param name="retryPolicy">Politique de calcul du délai avant nouvel envoi.</param>
    /// <exception cref="InvalidOperationException">Le lot est déjà dans un état final.</exception>
    public void RecordOutcome(DeliveryOutcome outcome, DateTimeOffset now, RetryPolicy retryPolicy)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(retryPolicy);
        EnsureUtc(now, nameof(now));
        if (State != DeliveryState.Pending)
        {
            throw new InvalidOperationException($"Le lot {BatchId} est déjà dans l'état final {State}.");
        }

        Attempts++;
        LastCode = outcome.Code;
        switch (outcome.Kind)
        {
            case DeliveryOutcomeKind.Accepted:
            case DeliveryOutcomeKind.Duplicate:
                State = DeliveryState.Confirmed;
                break;
            case DeliveryOutcomeKind.Rejected:
            case DeliveryOutcomeKind.Conflict:
                State = DeliveryState.Quarantined;
                break;
            case DeliveryOutcomeKind.Retry:
            case DeliveryOutcomeKind.NoResult:
                NextAttemptAt = now + retryPolicy.NextDelay(Attempts, outcome.RetryAfter);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(outcome), outcome.Kind, "Résultat de livraison inconnu.");
        }
    }

    private static DateTimeOffset EnsureUtc(DateTimeOffset moment, string parameterName)
    {
        if (moment == default || moment.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("La date doit être renseignée et exprimée en UTC.", parameterName);
        }

        return moment;
    }
}
