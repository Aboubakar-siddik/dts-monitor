using PcSentinel.Agent.Domain.Policies;

namespace PcSentinel.Agent.Application.Scheduling;

/// <summary>Conservation de la dernière politique de collecte appliquée.</summary>
public interface IPolicyStore
{
    /// <summary>Enregistre la politique appliquée comme seule politique active.</summary>
    /// <param name="policy">Politique reçue du serveur.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task SaveAppliedAsync(CollectionPolicy policy, CancellationToken cancellationToken);

    /// <summary>Charge la politique active.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Politique active, ou <see langword="null"/>.</returns>
    Task<CollectionPolicy?> LoadActiveAsync(CancellationToken cancellationToken);
}
