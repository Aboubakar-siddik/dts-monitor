using DtsMonitor.Agent.Domain.Inventory;

namespace DtsMonitor.Agent.Domain.Batches;

/// <summary>Lot contenant un relevé d'inventaire.</summary>
public sealed class InventoryBatch : LocalBatch
{
    /// <summary>Crée un lot d'inventaire.</summary>
    /// <param name="id">Identifiant stable du lot.</param>
    /// <param name="sequence">Numéro de séquence strictement positif.</param>
    /// <param name="createdAt">Date de création en UTC.</param>
    /// <param name="snapshot">Relevé d'inventaire.</param>
    public InventoryBatch(BatchId id, long sequence, DateTimeOffset createdAt, InventorySnapshot snapshot)
        : base(id, sequence, createdAt)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Snapshot = snapshot;
    }

    /// <summary>Relevé d'inventaire.</summary>
    public InventorySnapshot Snapshot { get; }
}
