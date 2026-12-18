using PcSentinel.Agent.Domain.Policies;

namespace PcSentinel.Agent.Application.Scheduling;

/// <summary>Règles de cadence dérivées de la politique de collecte.</summary>
public static class CollectionIntervals
{
    /// <summary>Intervalle minimal de mesure des volumes : l'espace disque évolue lentement.</summary>
    public static readonly TimeSpan MinVolumeInterval = TimeSpan.FromMinutes(5);

    /// <summary>Intervalle de relevé de l'inventaire ; l'envoi n'a lieu qu'en cas de changement ou d'échéance.</summary>
    public static readonly TimeSpan InventoryScanInterval = TimeSpan.FromHours(1);

    /// <summary>Mesures rapides (processeur, mémoire, réseau) : intervalle des mesures de la politique.</summary>
    /// <param name="policy">Politique en vigueur.</param>
    /// <returns>Intervalle.</returns>
    public static TimeSpan Measurements(CollectionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.Sample;
    }

    /// <summary>Volumes : intervalle des mesures, sans descendre sous <see cref="MinVolumeInterval"/>.</summary>
    /// <param name="policy">Politique en vigueur.</param>
    /// <returns>Intervalle.</returns>
    public static TimeSpan Volumes(CollectionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.Sample > MinVolumeInterval ? policy.Sample : MinVolumeInterval;
    }

    /// <summary>Relevé d'inventaire : toutes les heures, ou plus souvent si l'intervalle d'inventaire est plus court.</summary>
    /// <param name="policy">Politique en vigueur.</param>
    /// <returns>Intervalle.</returns>
    public static TimeSpan InventoryScan(CollectionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.Inventory < InventoryScanInterval ? policy.Inventory : InventoryScanInterval;
    }
}
