using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>Échec d'un collecteur lors d'une collecte.</summary>
/// <param name="Collector">Nom du collecteur.</param>
/// <param name="Reason">Raison lisible, sans donnée sensible.</param>
public sealed record CollectorFailure(string Collector, string Reason);

/// <summary>Résultat d'une collecte : observations produites et collecteurs en échec.</summary>
/// <param name="Observations">Observations de tous les collecteurs ayant répondu.</param>
/// <param name="Failures">Collecteurs en échec ou dépassant leur budget de temps.</param>
public sealed record CollectionResult(IReadOnlyList<Observation> Observations, IReadOnlyList<CollectorFailure> Failures);

/// <summary>
/// Exécute les collecteurs de façon isolée : l'échec ou la lenteur de l'un n'empêche pas les autres de produire
/// leurs mesures. Un collecteur qui dépasse son budget n'est pas relancé tant que son exécution précédente
/// n'est pas terminée, ce qui évite l'accumulation d'appels bloqués.
/// </summary>
public sealed class MeasurementCollectionRunner
{
    private readonly IMeasurementCollector[] _collectors;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _budget;
    private readonly Dictionary<string, Task<IReadOnlyList<Observation>>> _running = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>Crée l'exécuteur.</summary>
    /// <param name="collectors">Collecteurs, de noms distincts.</param>
    /// <param name="timeProvider">Horloge.</param>
    /// <param name="budget">Durée maximale accordée à chaque collecteur.</param>
    public MeasurementCollectionRunner(IEnumerable<IMeasurementCollector> collectors, TimeProvider timeProvider, TimeSpan budget)
    {
        ArgumentNullException.ThrowIfNull(collectors);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(budget, TimeSpan.Zero);
        _collectors = collectors.ToArray();
        if (_collectors.Select(collector => collector.Name).Distinct(StringComparer.Ordinal).Count() != _collectors.Length)
        {
            throw new ArgumentException("Chaque collecteur doit avoir un nom unique.", nameof(collectors));
        }

        _timeProvider = timeProvider;
        _budget = budget;
    }

    /// <summary>Réalise une collecte avec tous les collecteurs.</summary>
    /// <param name="cancellationToken">Annulation de l'attente.</param>
    /// <returns>Observations et échecs.</returns>
    public async Task<CollectionResult> RunAsync(CancellationToken cancellationToken)
    {
        var context = new CollectionContext(_timeProvider.GetUtcNow().ToUniversalTime(), _timeProvider.GetTimestamp(), _timeProvider.TimestampFrequency);
        var observations = new List<Observation>();
        var failures = new List<CollectorFailure>();

        var executions = new List<(IMeasurementCollector Collector, Task<IReadOnlyList<Observation>> Task)>();
        foreach (var collector in _collectors)
        {
            lock (_gate)
            {
                if (_running.TryGetValue(collector.Name, out var previous) && !previous.IsCompleted)
                {
                    failures.Add(new CollectorFailure(collector.Name, "Collecte précédente toujours en cours."));
                    continue;
                }

                var task = Task.Run(() => collector.Collect(context), CancellationToken.None);
                _running[collector.Name] = task;
                executions.Add((collector, task));
            }
        }

        foreach (var (collector, task) in executions)
        {
            try
            {
                observations.AddRange(await task.WaitAsync(_budget, _timeProvider, cancellationToken).ConfigureAwait(false));
            }
            catch (TimeoutException)
            {
                failures.Add(new CollectorFailure(collector.Name, $"Budget de {_budget.TotalSeconds:0.###} s dépassé."));
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
            {
                failures.Add(new CollectorFailure(collector.Name, $"Échec : {exception.GetType().Name}."));
            }
        }

        return new CollectionResult(observations, failures);
    }
}
