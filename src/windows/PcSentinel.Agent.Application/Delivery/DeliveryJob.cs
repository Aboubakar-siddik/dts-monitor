using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Outbox;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Delivery;
using PcSentinel.Agent.Domain.Policies;

namespace PcSentinel.Agent.Application.Delivery;

/// <summary>
/// Travail de livraison : envoie les lots échus par enveloppes de 50 au plus, applique le résultat de chaque lot
/// et ne retire un lot qu'après confirmation. En cas d'échec de la requête entière, l'envoi est suspendu avec un délai
/// croissant et aléatoire, au moins égal au <c>Retry-After</c> du serveur. Une enveloppe refusée en bloc est
/// redécoupée pour isoler le ou les lots en cause.
/// </summary>
public sealed class DeliveryJob : IScheduledJob
{
    /// <summary>Nom du travail.</summary>
    public const string JobName = "delivery";

    /// <summary>Nombre maximal de lots par enveloppe (contrat).</summary>
    public const int MaxBatchesPerRequest = 50;

    /// <summary>Nombre maximal d'enveloppes par exécution, pour résorber un retard sans monopoliser le réseau.</summary>
    public const int MaxRequestsPerRun = 20;

    /// <summary>Intervalle de vérification de la file.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private readonly IDeliveryOutbox _outbox;
    private readonly IEdgeAgentClient _client;
    private readonly RetryPolicy _retryPolicy;
    private readonly TimeProvider _timeProvider;
    private readonly IdentityState? _identity;
    private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;
    private TransportFailure? _pauseReason;
    private int _consecutiveFailures;

    /// <summary>Crée le travail.</summary>
    /// <param name="outbox">Boîte d'envoi durable.</param>
    /// <param name="client">Client du serveur local.</param>
    /// <param name="retryPolicy">Délais de nouvel essai.</param>
    /// <param name="timeProvider">Horloge.</param>
    /// <param name="timeout">Durée maximale d'une exécution.</param>
    /// <param name="identity">Installation courante, informée d'une révocation (<c>AGENT_REVOKED</c>).</param>
    public DeliveryJob(IDeliveryOutbox outbox, IEdgeAgentClient client, RetryPolicy retryPolicy, TimeProvider timeProvider, TimeSpan timeout, IdentityState? identity = null)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(retryPolicy);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        _outbox = outbox;
        _client = client;
        _retryPolicy = retryPolicy;
        _timeProvider = timeProvider;
        Timeout = timeout;
        _identity = identity;
    }

    /// <inheritdoc />
    public string Name => JobName;

    /// <inheritdoc />
    public TimeSpan Timeout { get; }

    /// <summary>Date jusqu'à laquelle l'envoi est suspendu après un échec de requête.</summary>
    public DateTimeOffset PausedUntil => _pausedUntil;

    /// <inheritdoc />
    public TimeSpan IntervalFor(CollectionPolicy policy) => Interval;

    /// <inheritdoc />
    public async Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        if (now < _pausedUntil)
        {
            return JobRunReport.Ok($"Envoi suspendu pendant {(_pausedUntil - now).TotalSeconds:0} s ({_pauseReason?.Describe()}).");
        }

        var tally = new Tally();
        var warnings = new List<string>();
        for (var request = 0; request < MaxRequestsPerRun; request++)
        {
            var due = await _outbox.ReadDueAsync(MaxBatchesPerRequest, cancellationToken).ConfigureAwait(false);
            tally.Unreadable += due.UnreadableCount;
            if (due.Entries.Count == 0)
            {
                break;
            }

            var failure = await SendAsync(due.Entries, tally, warnings, cancellationToken).ConfigureAwait(false);
            if (failure is not null)
            {
                Pause(failure);
                warnings.Add($"Envoi interrompu : {failure.Describe()}.");
                if (_identity is not null && IsRevocation(failure) && await _identity.ReportRevokedAsync(cancellationToken).ConfigureAwait(false))
                {
                    warnings.Add("Installation révoquée par le serveur : envoi arrêté, lots conservés, réenrôlement nécessaire.");
                }

                break;
            }

            _consecutiveFailures = 0;
            _pauseReason = null;
        }

        if (tally.Unreadable > 0)
        {
            warnings.Add($"{tally.Unreadable} lot(s) illisible(s) isolé(s) sans envoi.");
        }

        return new JobRunReport(
            $"{tally.Confirmed} lot(s) confirmé(s), {tally.Deferred} à renvoyer, {tally.Isolated} isolé(s).",
            warnings);
    }

    /// <summary>Envoie une enveloppe ; retourne l'échec qui doit interrompre la livraison, sinon <see langword="null"/>.</summary>
    private async Task<TransportFailure?> SendAsync(IReadOnlyList<OutboxEntry> entries, Tally tally, List<string> warnings, CancellationToken cancellationToken)
    {
        var result = await _client.SendBatchesAsync(entries.Select(entry => entry.Content).ToArray(), cancellationToken).ConfigureAwait(false);
        warnings.AddRange(result.Anomalies);
        var failure = result.Failure;

        if (failure is null)
        {
            await RecordAsync(
                entries,
                entry => result.Outcomes is not null && result.Outcomes.TryGetValue(entry.Delivery.BatchId, out var outcome) ? outcome : DeliveryOutcome.NoResult(),
                tally,
                cancellationToken).ConfigureAwait(false);
            return null;
        }

        if (failure.Kind == TransportFailureKind.RequestRejected)
        {
            if (entries.Count > 1)
            {
                var half = entries.Count / 2;
                return await SendAsync(entries.Take(half).ToArray(), tally, warnings, cancellationToken).ConfigureAwait(false)
                    ?? await SendAsync(entries.Skip(half).ToArray(), tally, warnings, cancellationToken).ConfigureAwait(false);
            }

            var code = failure.Code ?? $"HTTP_{failure.StatusCode}";
            await RecordAsync(entries, _ => DeliveryOutcome.Rejected(code), tally, cancellationToken).ConfigureAwait(false);
            return null;
        }

        var outcome = failure.Kind is TransportFailureKind.Throttled or TransportFailureKind.Unavailable
            ? DeliveryOutcome.Retry(failure.Code ?? (failure.Kind == TransportFailureKind.Throttled ? "THROTTLED" : "UNAVAILABLE"), failure.RetryAfter)
            : DeliveryOutcome.NoResult();
        await RecordAsync(entries, _ => outcome, tally, cancellationToken).ConfigureAwait(false);
        return failure;
    }

    private async Task RecordAsync(IReadOnlyList<OutboxEntry> entries, Func<OutboxEntry, DeliveryOutcome> outcomeOf, Tally tally, CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow().ToUniversalTime();
        foreach (var entry in entries)
        {
            entry.Delivery.RecordOutcome(outcomeOf(entry), now, _retryPolicy);
            switch (entry.Delivery.State)
            {
                case DeliveryState.Confirmed:
                    tally.Confirmed++;
                    break;
                case DeliveryState.Quarantined:
                    tally.Isolated++;
                    break;
                default:
                    tally.Deferred++;
                    break;
            }
        }

        // Les résultats déjà obtenus sont enregistrés même si l'arrêt est demandé : un lot confirmé n'est pas renvoyé.
        await _outbox.SaveOutcomesAsync(entries.Select(entry => entry.Delivery).ToArray(), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Indique si un échec signale la révocation de l'installation (E4).</summary>
    /// <param name="failure">Échec.</param>
    /// <returns><see langword="true"/> pour un 401 portant le code <c>AGENT_REVOKED</c>.</returns>
    public static bool IsRevocation(TransportFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.Kind == TransportFailureKind.Unauthorized && failure.Code == IdentityState.RevokedCode;
    }

    private void Pause(TransportFailure failure)
    {
        _consecutiveFailures++;
        var delay = _retryPolicy.NextDelay(_consecutiveFailures, failure.RetryAfter);
        if (failure.Kind is TransportFailureKind.Unauthorized or TransportFailureKind.Forbidden or TransportFailureKind.NotFound or TransportFailureKind.UntrustedServer)
        {
            // Problème d'identité ou de confiance : aucune insistance avant intervention (réenrôlement en tâche 4.8).
            delay = delay > _retryPolicy.MaxDelay ? delay : _retryPolicy.MaxDelay;
        }

        _pausedUntil = _timeProvider.GetUtcNow() + delay;
        _pauseReason = failure;
    }

    private sealed class Tally
    {
        public int Confirmed { get; set; }

        public int Deferred { get; set; }

        public int Isolated { get; set; }

        public int Unreadable { get; set; }
    }
}
