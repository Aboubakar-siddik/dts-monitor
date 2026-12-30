using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>Point d'historique : valeur valide retenue pour une minute.</summary>
/// <param name="Minute">Début de la minute, en UTC.</param>
/// <param name="Value">Dernière valeur valide mesurée pendant cette minute.</param>
public sealed record MeasurementPoint(DateTimeOffset Minute, double Value);

/// <summary>Série récente : dernière observation (valide ou non) et historique des valeurs valides.</summary>
/// <param name="Latest">Dernière observation reçue, avec sa qualité.</param>
/// <param name="History">Une valeur par minute, de la plus ancienne à la plus récente, sur la fenêtre retenue.</param>
public sealed record RecentSeries(Observation Latest, IReadOnlyList<MeasurementPoint> History);

/// <summary>
/// Mesures récentes du poste, gardées en mémoire pour l'interface locale (décision P1, tâche 4.11 partie 2) :
/// dernière observation de chaque série et une valeur par minute sur les 60 dernières minutes. Rien n'est écrit sur
/// disque ; l'historique repart à zéro au redémarrage du service. Une série non mise à jour depuis la fenêtre
/// entière (interface réseau retirée, volume démonté) disparaît.
/// </summary>
public sealed class RecentMeasurements(TimeProvider timeProvider)
{
    /// <summary>Durée d'historique conservée.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(60);

    private readonly Lock _lock = new();
    private readonly Dictionary<(Metric Metric, string Component), Entry> _series = [];

    /// <summary>Date de la première observation retenue depuis le démarrage, ou <see langword="null"/>.</summary>
    public DateTimeOffset? CollectingSince { get; private set; }

    /// <summary>Retient des observations.</summary>
    /// <param name="observations">Observations produites par un travail de mesure.</param>
    public void Record(IEnumerable<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        lock (_lock)
        {
            foreach (var observation in observations)
            {
                var key = (observation.Metric, observation.Component);
                if (!_series.TryGetValue(key, out var entry))
                {
                    entry = new Entry(observation);
                    _series[key] = entry;
                }

                if (observation.MeasuredAt >= entry.Latest.MeasuredAt)
                {
                    entry.Latest = observation;
                }

                if (observation.Value is { } value)
                {
                    var minute = Truncate(observation.MeasuredAt);
                    entry.History[minute] = value;
                }

                CollectingSince ??= observation.MeasuredAt;
            }

            Prune();
        }
    }

    /// <summary>Copie des séries récentes.</summary>
    /// <returns>Séries triées par indicateur puis composant.</returns>
    public IReadOnlyList<RecentSeries> Snapshot()
    {
        lock (_lock)
        {
            Prune();
            return _series
                .OrderBy(pair => pair.Key.Metric)
                .ThenBy(pair => pair.Key.Component, StringComparer.Ordinal)
                .Select(pair => new RecentSeries(pair.Value.Latest, pair.Value.History.Select(point => new MeasurementPoint(point.Key, point.Value)).ToArray()))
                .ToArray();
        }
    }

    private void Prune()
    {
        var limit = timeProvider.GetUtcNow() - Window;
        foreach (var (key, entry) in _series.ToArray())
        {
            foreach (var minute in entry.History.Keys.Where(minute => minute < limit).ToArray())
            {
                entry.History.Remove(minute);
            }

            if (entry.Latest.MeasuredAt < limit)
            {
                _series.Remove(key);
            }
        }
    }

    private static DateTimeOffset Truncate(DateTimeOffset at) =>
        new(at.UtcDateTime.Year, at.UtcDateTime.Month, at.UtcDateTime.Day, at.UtcDateTime.Hour, at.UtcDateTime.Minute, 0, TimeSpan.Zero);

    private sealed class Entry(Observation latest)
    {
        public Observation Latest { get; set; } = latest;

        public SortedDictionary<DateTimeOffset, double> History { get; } = [];
    }
}
