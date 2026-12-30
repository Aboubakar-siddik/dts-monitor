using DtsMonitor.Agent.Domain.Inventory;

namespace DtsMonitor.Agent.Application.Inventory;

/// <summary>Mémorise le dernier relevé d'inventaire mis en file (implémentation durable en tâche 4.6).</summary>
public interface IInventoryStateStore
{
    /// <summary>Lit l'état.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Dernier relevé mis en file, ou <see langword="null"/>.</returns>
    Task<InventoryQueueState?> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Enregistre l'état après une mise en file réussie.</summary>
    /// <param name="state">Nouvel état.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task WriteAsync(InventoryQueueState state, CancellationToken cancellationToken);
}
