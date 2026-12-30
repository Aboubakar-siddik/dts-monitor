using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Delivery;

namespace DtsMonitor.Agent.Domain.Tests;

public sealed class BatchDeliveryTests
{
    private static readonly RetryPolicy Policy = RetryPolicy.CreateDefault(() => 0);

    private static BatchDelivery NewDelivery() => new(BatchId.New(), 41, TestMoments.Now);

    [Fact]
    public void Un_nouveau_lot_est_immediatement_a_envoyer_mais_pas_retirable()
    {
        var delivery = NewDelivery();

        Assert.Equal(DeliveryState.Pending, delivery.State);
        Assert.True(delivery.IsDue(TestMoments.Now));
        Assert.False(delivery.CanBeRemoved);
    }

    [Fact]
    public void Une_acceptation_rend_le_lot_retirable()
    {
        var delivery = NewDelivery();

        delivery.RecordOutcome(DeliveryOutcome.Accepted(), TestMoments.Now, Policy);

        Assert.Equal(DeliveryState.Confirmed, delivery.State);
        Assert.True(delivery.CanBeRemoved);
        Assert.Equal(1, delivery.Attempts);
    }

    [Fact]
    public void Un_doublon_confirme_apres_perte_de_l_accuse_rend_le_lot_retirable()
    {
        var delivery = NewDelivery();
        delivery.RecordOutcome(DeliveryOutcome.NoResult(), TestMoments.Now, Policy);

        delivery.RecordOutcome(DeliveryOutcome.Duplicate(), TestMoments.Now.AddMinutes(1), Policy);

        Assert.True(delivery.CanBeRemoved);
        Assert.Equal(2, delivery.Attempts);
    }

    [Fact]
    public void Une_absence_de_resultat_garde_le_lot_et_reporte_l_envoi()
    {
        var delivery = NewDelivery();

        delivery.RecordOutcome(DeliveryOutcome.NoResult(), TestMoments.Now, Policy);

        Assert.Equal(DeliveryState.Pending, delivery.State);
        Assert.False(delivery.CanBeRemoved);
        Assert.False(delivery.IsDue(TestMoments.Now));
        Assert.True(delivery.IsDue(TestMoments.Now.AddSeconds(2.5)));
    }

    [Fact]
    public void Une_demande_de_nouvel_envoi_respecte_le_delai_du_serveur()
    {
        var delivery = NewDelivery();

        delivery.RecordOutcome(DeliveryOutcome.Retry("STORAGE_BUSY", TimeSpan.FromSeconds(60)), TestMoments.Now, Policy);

        Assert.Equal(TestMoments.Now.AddSeconds(60), delivery.NextAttemptAt);
        Assert.Equal("STORAGE_BUSY", delivery.LastCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Un_refus_ou_un_conflit_isole_le_lot_sans_le_considerer_livre(bool conflict)
    {
        var delivery = NewDelivery();
        var outcome = conflict ? DeliveryOutcome.Conflict("CONTENT_MISMATCH") : DeliveryOutcome.Rejected("SCHEMA_VERSION");

        delivery.RecordOutcome(outcome, TestMoments.Now, Policy);

        Assert.Equal(DeliveryState.Quarantined, delivery.State);
        Assert.False(delivery.CanBeRemoved);
        Assert.False(delivery.IsDue(TestMoments.Now.AddDays(1)));
    }

    [Fact]
    public void Un_lot_dans_un_etat_final_ne_peut_plus_changer()
    {
        var delivery = NewDelivery();
        delivery.RecordOutcome(DeliveryOutcome.Accepted(), TestMoments.Now, Policy);

        Assert.Throws<InvalidOperationException>(() =>
            delivery.RecordOutcome(DeliveryOutcome.Rejected("LATE"), TestMoments.Now, Policy));
    }

    [Fact]
    public void Les_delais_s_allongent_a_chaque_echec_successif()
    {
        var delivery = NewDelivery();
        var previous = TimeSpan.Zero;

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var now = delivery.NextAttemptAt;
            delivery.RecordOutcome(DeliveryOutcome.NoResult(), now, Policy);
            var wait = delivery.NextAttemptAt - now;
            Assert.True(wait > previous);
            previous = wait;
        }
    }

    [Fact]
    public void Un_suivi_reconstitue_conserve_son_etat()
    {
        var id = BatchId.New();

        var restored = BatchDelivery.Restore(id, 7, TestMoments.Now, DeliveryState.Pending, 3, TestMoments.Now.AddMinutes(1), "STORAGE_BUSY");

        Assert.Equal(id, restored.BatchId);
        Assert.Equal(3, restored.Attempts);
        Assert.False(restored.IsDue(TestMoments.Now));
    }

    [Fact]
    public void Un_suivi_reconstitue_incoherent_est_refuse()
    {
        Assert.Throws<ArgumentException>(() =>
            BatchDelivery.Restore(BatchId.New(), 7, TestMoments.Now, DeliveryState.Pending, 0, TestMoments.Now.AddMinutes(-1), null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Un_resultat_negatif_sans_code_est_refuse(string code)
    {
        Assert.Throws<ArgumentException>(() => DeliveryOutcome.Rejected(code));
    }

    [Fact]
    public void Un_delai_serveur_hors_bornes_est_refuse()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DeliveryOutcome.Retry("BUSY", TimeSpan.FromDays(2)));
    }
}
