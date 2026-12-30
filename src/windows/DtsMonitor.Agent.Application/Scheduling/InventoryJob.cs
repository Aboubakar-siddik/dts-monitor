using DtsMonitor.Agent.Application.Inventory;
using DtsMonitor.Agent.Application.Outbox;
using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Inventory;
using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Application.Scheduling;

/// <summary>
/// Travail d'inventaire : relève l'inventaire toutes les heures et ne le met en file que s'il a changé
/// ou si l'intervalle d'inventaire de la politique est écoulé.
/// </summary>
public sealed class InventoryJob : IScheduledJob
{
    /// <summary>Nom du travail.</summary>
    public const string JobName = "inventory";

    private readonly InventoryCollector _collector;
    private readonly IInventoryStateStore _state;
    private readonly IBatchOutbox _queue;
    private readonly CollectionPolicyHolder _policy;
    private readonly TimeProvider _timeProvider;

    /// <summary>Crée le travail.</summary>
    /// <param name="collector">Collecteur d'inventaire.</param>
    /// <param name="state">Dernier relevé mis en file.</param>
    /// <param name="queue">File durable.</param>
    /// <param name="policy">Politique en vigueur.</param>
    /// <param name="timeProvider">Horloge.</param>
    /// <param name="timeout">Durée maximale d'une exécution.</param>
    public InventoryJob(InventoryCollector collector, IInventoryStateStore state, IBatchOutbox queue, CollectionPolicyHolder policy, TimeProvider timeProvider, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(collector);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        _collector = collector;
        _state = state;
        _queue = queue;
        _policy = policy;
        _timeProvider = timeProvider;
        Timeout = timeout;
    }

    /// <inheritdoc />
    public string Name => JobName;

    /// <inheritdoc />
    public TimeSpan Timeout { get; }

    /// <inheritdoc />
    public TimeSpan IntervalFor(CollectionPolicy policy) => CollectionIntervals.InventoryScan(policy);

    /// <inheritdoc />
    public async Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken)
    {
        var collected = await _collector.CollectAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = collected.Snapshot;
        var warnings = collected.Sections
            .Where(section => section.Failure is not null)
            .Select(section => $"{section.Section} : {section.Failure}")
            .ToArray();

        var previous = await _state.ReadAsync(cancellationToken).ConfigureAwait(false);
        var now = _timeProvider.GetUtcNow().ToUniversalTime();
        var reason = InventoryRefreshRule.Evaluate(snapshot, previous, _policy.Current.Inventory, now);
        if (!InventoryRefreshRule.ShouldQueue(reason))
        {
            return new JobRunReport($"Relevé de {snapshot.Items.Count} élément(s) non envoyé : {Describe(reason)}.", warnings);
        }

        await _queue.EnqueueAsync([BatchDraft.ForInventory(snapshot)], cancellationToken).ConfigureAwait(false);

        // Le lot est déjà en file : l'état est enregistré même si l'arrêt est demandé entre-temps,
        // afin d'éviter un second envoi identique au redémarrage.
        await _state.WriteAsync(new InventoryQueueState(snapshot.Fingerprint, now), CancellationToken.None).ConfigureAwait(false);
        return new JobRunReport($"Relevé de {snapshot.Items.Count} élément(s) mis en file ({Describe(reason)}).", warnings);
    }

    private static string Describe(InventoryRefreshReason reason) => reason switch
    {
        InventoryRefreshReason.FirstSnapshot => "premier relevé",
        InventoryRefreshReason.Changed => "contenu modifié",
        InventoryRefreshReason.IntervalElapsed => "intervalle d'inventaire écoulé",
        InventoryRefreshReason.ClockMovedBack => "horloge reculée",
        InventoryRefreshReason.Unchanged => "aucun changement",
        InventoryRefreshReason.Empty => "aucune section lue",
        _ => reason.ToString(),
    };
}
