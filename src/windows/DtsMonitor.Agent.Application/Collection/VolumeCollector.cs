using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>Espace libre des volumes locaux fixes. Un volume illisible est signalé, jamais compté comme vide.</summary>
public sealed class VolumeCollector(IVolumeSource source) : IMeasurementCollector
{
    /// <inheritdoc />
    public string Name => "volumes";

    /// <inheritdoc />
    public IReadOnlyList<Observation> Collect(CollectionContext context) =>
        source.ReadFixedVolumes()
            .Select(volume => volume is { Quality: ObservationQuality.Valid, FreeBytes: >= 0 }
                ? Observation.Valid(Metric.VolumeFree, CollectorQuality.Component(volume.Name), context.MeasuredAt, volume.FreeBytes.Value)
                : Observation.Unavailable(
                    Metric.VolumeFree,
                    CollectorQuality.Component(volume.Name),
                    context.MeasuredAt,
                    volume.Quality == ObservationQuality.Valid ? ObservationQuality.Error : volume.Quality))
            .ToArray();
}
