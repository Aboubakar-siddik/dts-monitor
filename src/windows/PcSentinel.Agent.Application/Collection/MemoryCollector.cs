using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Application.Collection;

/// <summary>Mémoire physique utilisée et disponible.</summary>
public sealed class MemoryCollector(IMemoryStatusSource source) : IMeasurementCollector
{
    private const string Component = "system";

    /// <inheritdoc />
    public string Name => "memory";

    /// <inheritdoc />
    public IReadOnlyList<Observation> Collect(CollectionContext context)
    {
        MemoryStatus status;
        try
        {
            status = source.Read();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Unavailable(context, CollectorQuality.FromException(exception));
        }

        if (status.TotalBytes == 0 || status.AvailableBytes > status.TotalBytes)
        {
            return Unavailable(context, ObservationQuality.Error);
        }

        return
        [
            Observation.Valid(Metric.MemoryUsed, Component, context.MeasuredAt, status.TotalBytes - status.AvailableBytes),
            Observation.Valid(Metric.MemoryAvailable, Component, context.MeasuredAt, status.AvailableBytes),
        ];
    }

    private static Observation[] Unavailable(CollectionContext context, ObservationQuality quality) =>
    [
        Observation.Unavailable(Metric.MemoryUsed, Component, context.MeasuredAt, quality),
        Observation.Unavailable(Metric.MemoryAvailable, Component, context.MeasuredAt, quality),
    ];
}
