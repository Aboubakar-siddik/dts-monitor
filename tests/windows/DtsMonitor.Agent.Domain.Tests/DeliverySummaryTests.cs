using DtsMonitor.Agent.Domain.Delivery;

namespace DtsMonitor.Agent.Domain.Tests;

public sealed class DeliverySummaryTests
{
    private const long Quota = 1_000;

    [Fact]
    public void Une_file_vide_est_a_jour()
    {
        var summary = new DeliverySummary(0, 0, null, TestMoments.Now, 10, Quota);

        Assert.Equal(DeliveryHealth.UpToDate, summary.Health);
        Assert.Null(summary.OldestPendingAge(TestMoments.Now));
    }

    [Fact]
    public void Des_lots_en_attente_sont_signales_avec_leur_anciennete()
    {
        var summary = new DeliverySummary(12, 0, TestMoments.Now.AddMinutes(-11), TestMoments.Now.AddMinutes(-12), 100, Quota);

        Assert.Equal(DeliveryHealth.Pending, summary.Health);
        Assert.Equal(TimeSpan.FromMinutes(11), summary.OldestPendingAge(TestMoments.Now));
    }

    [Theory]
    [InlineData(800, DeliveryHealth.QuotaThreatened)]
    [InlineData(999, DeliveryHealth.QuotaThreatened)]
    [InlineData(1_000, DeliveryHealth.StorageFull)]
    [InlineData(1_500, DeliveryHealth.StorageFull)]
    public void L_espace_disque_est_prioritaire_sur_le_nombre_de_lots(long used, DeliveryHealth expected)
    {
        var summary = new DeliverySummary(3, 0, TestMoments.Now, null, used, Quota);

        Assert.Equal(expected, summary.Health);
    }

    [Fact]
    public void Une_date_de_plus_ancien_lot_sans_lot_en_attente_est_incoherente()
    {
        Assert.Throws<ArgumentException>(() => new DeliverySummary(0, 0, TestMoments.Now, null, 0, Quota));
    }

    [Fact]
    public void Un_quota_nul_est_refuse()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DeliverySummary(0, 0, null, null, 0, 0));
    }
}
