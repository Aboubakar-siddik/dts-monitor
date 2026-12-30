using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Inventory;
using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Domain.Tests;

public sealed class BatchDraftTests
{
    private static Observation[] Observations(int count) =>
        Enumerable.Range(0, count)
            .Select(index => Observation.Valid(Metric.CpuUsage, $"c{index}", TestMoments.Now, 10))
            .ToArray();

    [Fact]
    public void Plus_de_500_observations_sont_decoupees_dans_l_ordre()
    {
        var observations = Observations(1201);

        var drafts = BatchDraft.ForMeasurements(observations);

        Assert.Equal([500, 500, 201], drafts.Cast<MeasurementBatchDraft>().Select(d => d.Observations.Count));
        Assert.Equal(observations, drafts.Cast<MeasurementBatchDraft>().SelectMany(d => d.Observations));
    }

    [Fact]
    public void Aucune_observation_ne_produit_aucun_lot()
    {
        Assert.Empty(BatchDraft.ForMeasurements([]));
    }

    [Fact]
    public void Le_lot_definitif_porte_l_identifiant_et_la_sequence_attribues()
    {
        var draft = BatchDraft.ForMeasurements(Observations(3)).Single();
        var id = BatchId.New();

        var batch = Assert.IsType<MeasurementBatch>(draft.ToBatch(id, 42, TestMoments.Now));

        Assert.Equal(id, batch.Id);
        Assert.Equal(42, batch.Sequence);
        Assert.Equal(3, batch.Observations.Count);
    }

    [Fact]
    public void Un_brouillon_d_inventaire_produit_un_lot_d_inventaire()
    {
        var snapshot = new InventorySnapshot(TestMoments.Now, InventoryCoverage.Complete, "POSTE-01", [InventoryItem.Create(InventoryItemKind.Software, "Outil")!]);

        var batch = Assert.IsType<InventoryBatch>(BatchDraft.ForInventory(snapshot).ToBatch(BatchId.New(), 1, TestMoments.Now));

        Assert.Same(snapshot, batch.Snapshot);
    }
}
