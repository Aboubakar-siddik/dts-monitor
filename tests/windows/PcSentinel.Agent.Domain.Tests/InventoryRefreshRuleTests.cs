using PcSentinel.Agent.Domain.Inventory;

namespace PcSentinel.Agent.Domain.Tests;

public sealed class InventoryRefreshRuleTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private static InventorySnapshot Snapshot(params string[] labels) =>
        new(TestMoments.Now, InventoryCoverage.Complete, "POSTE-01", labels.Select(label => InventoryItem.Create(InventoryItemKind.Software, label)!));

    [Fact]
    public void Le_premier_releve_est_envoye()
    {
        var reason = InventoryRefreshRule.Evaluate(Snapshot("A"), null, Interval, TestMoments.Now);

        Assert.Equal(InventoryRefreshReason.FirstSnapshot, reason);
        Assert.True(InventoryRefreshRule.ShouldQueue(reason));
    }

    [Fact]
    public void Un_releve_identique_avant_l_intervalle_n_est_pas_envoye()
    {
        var snapshot = Snapshot("A");
        var previous = new InventoryQueueState(snapshot.Fingerprint, TestMoments.Now.AddHours(-23));

        var reason = InventoryRefreshRule.Evaluate(snapshot, previous, Interval, TestMoments.Now);

        Assert.Equal(InventoryRefreshReason.Unchanged, reason);
        Assert.False(InventoryRefreshRule.ShouldQueue(reason));
    }

    [Fact]
    public void Un_releve_identique_est_renvoye_a_l_echeance()
    {
        var snapshot = Snapshot("A");
        var previous = new InventoryQueueState(snapshot.Fingerprint, TestMoments.Now.AddHours(-24));

        Assert.Equal(InventoryRefreshReason.IntervalElapsed, InventoryRefreshRule.Evaluate(snapshot, previous, Interval, TestMoments.Now));
    }

    [Fact]
    public void Un_releve_modifie_est_envoye_immediatement()
    {
        var previous = new InventoryQueueState(Snapshot("A").Fingerprint, TestMoments.Now.AddMinutes(-5));

        Assert.Equal(InventoryRefreshReason.Changed, InventoryRefreshRule.Evaluate(Snapshot("A", "B"), previous, Interval, TestMoments.Now));
    }

    [Fact]
    public void Un_recul_de_l_horloge_provoque_un_renvoi()
    {
        var snapshot = Snapshot("A");
        var previous = new InventoryQueueState(snapshot.Fingerprint, TestMoments.Now.AddHours(2));

        Assert.Equal(InventoryRefreshReason.ClockMovedBack, InventoryRefreshRule.Evaluate(snapshot, previous, Interval, TestMoments.Now));
    }

    [Fact]
    public void Un_releve_vide_n_est_jamais_envoye()
    {
        var empty = new InventorySnapshot(TestMoments.Now, InventoryCoverage.Partial, null, []);

        var reason = InventoryRefreshRule.Evaluate(empty, null, Interval, TestMoments.Now);

        Assert.Equal(InventoryRefreshReason.Empty, reason);
        Assert.False(InventoryRefreshRule.ShouldQueue(reason));
    }
}
