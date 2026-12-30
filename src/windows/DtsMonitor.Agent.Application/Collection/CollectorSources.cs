using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>Temps processeur cumulés depuis le démarrage, en unités de 100 ns (le temps noyau inclut le temps d'inactivité).</summary>
/// <param name="IdleTicks">Temps d'inactivité cumulé.</param>
/// <param name="KernelTicks">Temps noyau cumulé, inactivité comprise.</param>
/// <param name="UserTicks">Temps utilisateur cumulé.</param>
public readonly record struct CpuTimesSample(long IdleTicks, long KernelTicks, long UserTicks);

/// <summary>Lecture des temps processeur cumulés.</summary>
public interface ISystemTimesSource
{
    /// <summary>Lit les temps cumulés.</summary>
    /// <returns>Échantillon courant.</returns>
    CpuTimesSample Read();
}

/// <summary>État de la mémoire physique.</summary>
/// <param name="TotalBytes">Mémoire physique totale.</param>
/// <param name="AvailableBytes">Mémoire physique disponible.</param>
public readonly record struct MemoryStatus(ulong TotalBytes, ulong AvailableBytes);

/// <summary>Lecture de l'état de la mémoire physique.</summary>
public interface IMemoryStatusSource
{
    /// <summary>Lit l'état courant.</summary>
    /// <returns>État de la mémoire.</returns>
    MemoryStatus Read();
}

/// <summary>Lecture d'un volume local fixe.</summary>
/// <param name="Name">Repère du volume (par exemple « C: »).</param>
/// <param name="TotalBytes">Capacité, si elle a pu être lue.</param>
/// <param name="FreeBytes">Espace libre, si la lecture a réussi.</param>
/// <param name="Quality">Qualité de la lecture ; <see cref="ObservationQuality.Valid"/> exige un espace libre.</param>
public readonly record struct VolumeReading(string Name, long? TotalBytes, long? FreeBytes, ObservationQuality Quality);

/// <summary>Lecture des volumes locaux fixes.</summary>
public interface IVolumeSource
{
    /// <summary>Lit les volumes fixes.</summary>
    /// <returns>Une lecture par volume.</returns>
    IReadOnlyList<VolumeReading> ReadFixedVolumes();
}

/// <summary>Compteurs cumulés d'une interface réseau active.</summary>
/// <param name="InterfaceId">Identifiant stable de l'interface.</param>
/// <param name="Name">Nom affiché de l'interface.</param>
/// <param name="BytesReceived">Octets reçus cumulés.</param>
/// <param name="BytesSent">Octets émis cumulés.</param>
public readonly record struct NetworkCounters(string InterfaceId, string Name, long BytesReceived, long BytesSent);

/// <summary>Lecture des compteurs des interfaces réseau actives.</summary>
public interface INetworkCounterSource
{
    /// <summary>Lit les compteurs des interfaces actives (hors bouclage et tunnels).</summary>
    /// <returns>Compteurs par interface.</returns>
    IReadOnlyList<NetworkCounters> ReadActiveInterfaces();
}
