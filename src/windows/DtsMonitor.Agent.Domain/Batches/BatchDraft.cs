using DtsMonitor.Agent.Domain.Inventory;
using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Domain.Batches;

/// <summary>
/// Contenu d'un lot avant son écriture dans la file : l'identifiant et le numéro de séquence sont attribués
/// par la file au moment de l'écriture, de façon atomique.
/// </summary>
public abstract class BatchDraft
{
    private protected BatchDraft()
    {
    }

    /// <summary>Découpe des observations en brouillons d'au plus <see cref="MeasurementBatch.MaxObservations"/> éléments.</summary>
    /// <param name="observations">Observations, dans leur ordre de collecte.</param>
    /// <returns>Brouillons, vide s'il n'y a aucune observation.</returns>
    public static IReadOnlyList<BatchDraft> ForMeasurements(IEnumerable<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        return observations
            .Chunk(MeasurementBatch.MaxObservations)
            .Select(chunk => (BatchDraft)new MeasurementBatchDraft(chunk))
            .ToArray();
    }

    /// <summary>Crée le brouillon d'un lot d'inventaire.</summary>
    /// <param name="snapshot">Relevé d'inventaire.</param>
    /// <returns>Brouillon.</returns>
    public static BatchDraft ForInventory(InventorySnapshot snapshot) => new InventoryBatchDraft(snapshot);

    /// <summary>Construit le lot définitif.</summary>
    /// <param name="id">Identifiant attribué par la file.</param>
    /// <param name="sequence">Numéro de séquence attribué par la file.</param>
    /// <param name="createdAt">Date d'écriture en UTC.</param>
    /// <returns>Lot immuable.</returns>
    public abstract LocalBatch ToBatch(BatchId id, long sequence, DateTimeOffset createdAt);
}

/// <summary>Brouillon d'un lot d'observations.</summary>
public sealed class MeasurementBatchDraft : BatchDraft
{
    internal MeasurementBatchDraft(IReadOnlyList<Observation> observations)
    {
        Observations = observations;
    }

    /// <summary>Observations du futur lot.</summary>
    public IReadOnlyList<Observation> Observations { get; }

    /// <inheritdoc />
    public override LocalBatch ToBatch(BatchId id, long sequence, DateTimeOffset createdAt) =>
        new MeasurementBatch(id, sequence, createdAt, Observations);
}

/// <summary>Brouillon d'un lot d'inventaire.</summary>
public sealed class InventoryBatchDraft : BatchDraft
{
    internal InventoryBatchDraft(InventorySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Snapshot = snapshot;
    }

    /// <summary>Relevé du futur lot.</summary>
    public InventorySnapshot Snapshot { get; }

    /// <inheritdoc />
    public override LocalBatch ToBatch(BatchId id, long sequence, DateTimeOffset createdAt) =>
        new InventoryBatch(id, sequence, createdAt, Snapshot);
}
