namespace PcSentinel.Agent.Domain.Observations;

/// <summary>Unités de mesure prévues par le contrat d'échange.</summary>
public enum MeasurementUnit
{
    /// <summary>Pourcentage compris entre 0 et 100.</summary>
    Percent,

    /// <summary>Octets.</summary>
    Bytes,

    /// <summary>Octets par seconde.</summary>
    BytesPerSecond,

    /// <summary>Degrés Celsius.</summary>
    Celsius,
}
