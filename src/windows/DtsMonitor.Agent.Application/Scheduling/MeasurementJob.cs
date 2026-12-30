using DtsMonitor.Agent.Application.Collection;
using DtsMonitor.Agent.Application.Outbox;
using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Application.Scheduling;

/// <summary>
/// Travail de mesure : exécute un groupe de collecteurs, découpe les observations en lots d'au plus
/// 500 éléments et les écrit dans la file durable.
/// </summary>
public sealed class MeasurementJob : IScheduledJob
{
    private readonly MeasurementCollectionRunner _runner;
    private readonly IBatchOutbox _queue;
    private readonly Func<CollectionPolicy, TimeSpan> _interval;
    private readonly RecentMeasurements? _recent;

    /// <summary>Crée le travail.</summary>
    /// <param name="name">Nom unique du travail.</param>
    /// <param name="runner">Collecteurs du groupe.</param>
    /// <param name="queue">File durable.</param>
    /// <param name="interval">Règle de cadence, par exemple <see cref="CollectionIntervals.Measurements"/>.</param>
    /// <param name="timeout">Durée maximale d'une exécution.</param>
    /// <param name="recent">Mesures récentes affichées par l'interface locale, le cas échéant.</param>
    public MeasurementJob(string name, MeasurementCollectionRunner runner, IBatchOutbox queue, Func<CollectionPolicy, TimeSpan> interval, TimeSpan timeout, RecentMeasurements? recent = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(interval);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        Name = name;
        _runner = runner;
        _queue = queue;
        _interval = interval;
        Timeout = timeout;
        _recent = recent;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public TimeSpan Timeout { get; }

    /// <inheritdoc />
    public TimeSpan IntervalFor(CollectionPolicy policy) => _interval(policy);

    /// <inheritdoc />
    public async Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(cancellationToken).ConfigureAwait(false);
        var warnings = result.Failures.Select(failure => $"{failure.Collector} : {failure.Reason}").ToArray();
        _recent?.Record(result.Observations);
        var drafts = BatchDraft.ForMeasurements(result.Observations);
        if (drafts.Count == 0)
        {
            return new JobRunReport("Aucune observation produite.", warnings);
        }

        var batches = await _queue.EnqueueAsync(drafts, cancellationToken).ConfigureAwait(false);
        return new JobRunReport($"{result.Observations.Count} observation(s) mise(s) en file dans {batches.Count} lot(s).", warnings);
    }
}
