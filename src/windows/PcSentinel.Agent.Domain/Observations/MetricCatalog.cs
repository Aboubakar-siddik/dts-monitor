namespace PcSentinel.Agent.Domain.Observations;

/// <summary>Unités et bornes de validité des indicateurs.</summary>
public static class MetricCatalog
{
    /// <summary>Retourne l'unité imposée pour un indicateur.</summary>
    /// <param name="metric">Indicateur.</param>
    /// <returns>Unité de mesure de l'indicateur.</returns>
    public static MeasurementUnit UnitOf(Metric metric) => metric switch
    {
        Metric.CpuUsage or Metric.GpuUsage => MeasurementUnit.Percent,
        Metric.MemoryUsed or Metric.MemoryAvailable or Metric.VolumeFree => MeasurementUnit.Bytes,
        Metric.NetworkReceived or Metric.NetworkSent => MeasurementUnit.BytesPerSecond,
        Metric.Temperature => MeasurementUnit.Celsius,
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "Indicateur inconnu."),
    };

    /// <summary>Indique si une valeur finie respecte les bornes de l'unité de l'indicateur.</summary>
    /// <param name="metric">Indicateur.</param>
    /// <param name="value">Valeur mesurée.</param>
    /// <returns><see langword="true"/> si la valeur est finie et dans les bornes.</returns>
    public static bool IsWithinRange(Metric metric, double value) =>
        double.IsFinite(value) && UnitOf(metric) switch
        {
            MeasurementUnit.Percent => value is >= 0 and <= 100,
            MeasurementUnit.Bytes or MeasurementUnit.BytesPerSecond => value >= 0,
            MeasurementUnit.Celsius => true,
            _ => false,
        };
}
