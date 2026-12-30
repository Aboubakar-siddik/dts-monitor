using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>
/// Charge processeur moyenne entre deux collectes. La première collecte, ou toute collecte suivant une
/// incohérence des compteurs, est marquée « en préparation » plutôt que de produire une fausse valeur.
/// </summary>
public sealed class CpuUsageCollector(ISystemTimesSource source) : IMeasurementCollector
{
    private const string Component = "system";
    private CpuTimesSample? _previous;

    /// <inheritdoc />
    public string Name => "cpu";

    /// <inheritdoc />
    public IReadOnlyList<Observation> Collect(CollectionContext context)
    {
        CpuTimesSample current;
        try
        {
            current = source.Read();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _previous = null;
            return [Observation.Unavailable(Metric.CpuUsage, Component, context.MeasuredAt, CollectorQuality.FromException(exception))];
        }

        var previous = _previous;
        _previous = current;
        if (previous is not { } before)
        {
            return [Observation.Unavailable(Metric.CpuUsage, Component, context.MeasuredAt, ObservationQuality.Warming)];
        }

        var idle = current.IdleTicks - before.IdleTicks;
        var total = (current.KernelTicks - before.KernelTicks) + (current.UserTicks - before.UserTicks);
        if (idle < 0 || total <= 0 || idle > total)
        {
            return [Observation.Unavailable(Metric.CpuUsage, Component, context.MeasuredAt, ObservationQuality.Warming)];
        }

        var usage = Math.Round(100.0 * (total - idle) / total, 2);
        return [Observation.Valid(Metric.CpuUsage, Component, context.MeasuredAt, Math.Clamp(usage, 0, 100))];
    }
}
