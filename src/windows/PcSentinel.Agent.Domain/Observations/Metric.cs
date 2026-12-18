namespace PcSentinel.Agent.Domain.Observations;

/// <summary>
/// Indicateurs mesurés par l'agent. Chaque indicateur possède une unité imposée (voir <see cref="MetricCatalog"/>).
/// </summary>
public enum Metric
{
    /// <summary>Charge du processeur sur l'intervalle de mesure, en pourcentage.</summary>
    CpuUsage,

    /// <summary>Mémoire physique utilisée, en octets.</summary>
    MemoryUsed,

    /// <summary>Mémoire physique disponible, en octets.</summary>
    MemoryAvailable,

    /// <summary>Espace libre d'un volume, en octets.</summary>
    VolumeFree,

    /// <summary>Débit reçu par une interface réseau, en octets par seconde.</summary>
    NetworkReceived,

    /// <summary>Débit émis par une interface réseau, en octets par seconde.</summary>
    NetworkSent,

    /// <summary>Utilisation d'une carte graphique, en pourcentage (P2).</summary>
    GpuUsage,

    /// <summary>Température d'un composant, en degrés Celsius (P2).</summary>
    Temperature,
}
