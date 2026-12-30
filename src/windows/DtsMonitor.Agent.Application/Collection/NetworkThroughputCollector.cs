using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>
/// Débits moyens reçus et émis par interface entre deux collectes, calculés sur l'horloge monotone.
/// Une nouvelle interface, un compteur remis à zéro ou une durée nulle donnent une mesure « en préparation ».
/// </summary>
public sealed class NetworkThroughputCollector(INetworkCounterSource source) : IMeasurementCollector
{
    private readonly Dictionary<string, (NetworkCounters Counters, long Timestamp)> _previous = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public string Name => "network";

    /// <inheritdoc />
    public IReadOnlyList<Observation> Collect(CollectionContext context)
    {
        var interfaces = source.ReadActiveInterfaces();
        var observations = new List<Observation>(interfaces.Count * 2);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var current in interfaces)
        {
            if (!seen.Add(current.InterfaceId))
            {
                continue;
            }

            var component = CollectorQuality.Component(current.Name);
            var hasPrevious = _previous.TryGetValue(current.InterfaceId, out var previous);
            _previous[current.InterfaceId] = (current, context.Timestamp);

            var elapsedSeconds = hasPrevious && context.TimestampFrequency > 0
                ? (double)(context.Timestamp - previous.Timestamp) / context.TimestampFrequency
                : 0;
            var received = current.BytesReceived - previous.Counters.BytesReceived;
            var sent = current.BytesSent - previous.Counters.BytesSent;

            if (!hasPrevious || elapsedSeconds <= 0 || received < 0 || sent < 0)
            {
                observations.Add(Observation.Unavailable(Metric.NetworkReceived, component, context.MeasuredAt, ObservationQuality.Warming));
                observations.Add(Observation.Unavailable(Metric.NetworkSent, component, context.MeasuredAt, ObservationQuality.Warming));
                continue;
            }

            observations.Add(Observation.Valid(Metric.NetworkReceived, component, context.MeasuredAt, Math.Round(received / elapsedSeconds, 2)));
            observations.Add(Observation.Valid(Metric.NetworkSent, component, context.MeasuredAt, Math.Round(sent / elapsedSeconds, 2)));
        }

        foreach (var removed in _previous.Keys.Where(key => !seen.Contains(key)).ToArray())
        {
            _previous.Remove(removed);
        }

        return observations;
    }
}
