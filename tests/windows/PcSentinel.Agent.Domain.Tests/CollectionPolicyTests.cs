using PcSentinel.Agent.Domain.Policies;

namespace PcSentinel.Agent.Domain.Tests;

public sealed class CollectionPolicyTests
{
    [Fact]
    public void La_politique_locale_par_defaut_est_30_s_60_s_24_h()
    {
        var policy = CollectionPolicy.LocalDefault;

        Assert.Equal(0, policy.Revision);
        Assert.True(policy.IsLocalDefault);
        Assert.Equal(TimeSpan.FromSeconds(30), policy.Heartbeat);
        Assert.Equal(TimeSpan.FromSeconds(60), policy.Sample);
        Assert.Equal(TimeSpan.FromHours(24), policy.Inventory);
    }

    [Theory]
    [InlineData(15, 30, 1)]
    [InlineData(3600, 86_400, 168)]
    public void Les_bornes_du_contrat_sont_acceptees(int heartbeat, int sample, int inventory)
    {
        var decision = CollectionPolicy.LocalDefault.Evaluate(1, heartbeat, sample, inventory);

        Assert.True(decision.Applied);
        Assert.True(decision.Changed);
        Assert.Null(decision.RejectionCode);
        Assert.Equal(TimeSpan.FromSeconds(sample), decision.Effective.Sample);
        Assert.Equal(TimeSpan.FromHours(inventory), decision.Effective.Inventory);
    }

    [Theory]
    [InlineData(14, 60, 24)]
    [InlineData(3601, 60, 24)]
    [InlineData(30, 29, 24)]
    [InlineData(30, 86_401, 24)]
    [InlineData(30, 60, 0)]
    [InlineData(30, 60, 169)]
    public void Un_intervalle_hors_bornes_est_refuse_et_la_politique_conservee(int heartbeat, int sample, int inventory)
    {
        var current = CollectionPolicy.LocalDefault.Evaluate(4, 60, 120, 12).Effective;

        var decision = current.Evaluate(5, heartbeat, sample, inventory);

        Assert.False(decision.Applied);
        Assert.Equal(PolicyRejectionCodes.IntervalOutOfBounds, decision.RejectionCode);
        Assert.Equal(5, decision.Revision);
        Assert.Same(current, decision.Effective);
    }

    [Fact]
    public void Une_revision_anterieure_est_refusee()
    {
        var current = CollectionPolicy.LocalDefault.Evaluate(7, 30, 60, 24).Effective;

        var decision = current.Evaluate(6, 30, 120, 24);

        Assert.False(decision.Applied);
        Assert.Equal(PolicyRejectionCodes.StaleRevision, decision.RejectionCode);
        Assert.Same(current, decision.Effective);
    }

    [Fact]
    public void La_meme_revision_identique_est_acceptee_sans_changement()
    {
        var current = CollectionPolicy.LocalDefault.Evaluate(7, 30, 60, 24).Effective;

        var decision = current.Evaluate(7, 30, 60, 24);

        Assert.True(decision.Applied);
        Assert.False(decision.Changed);
        Assert.Same(current, decision.Effective);
    }

    [Fact]
    public void La_meme_revision_au_contenu_different_est_refusee()
    {
        var current = CollectionPolicy.LocalDefault.Evaluate(7, 30, 60, 24).Effective;

        var decision = current.Evaluate(7, 30, 90, 24);

        Assert.False(decision.Applied);
        Assert.Equal(PolicyRejectionCodes.StaleRevision, decision.RejectionCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Une_revision_non_positive_est_refusee(long revision)
    {
        var decision = CollectionPolicy.LocalDefault.Evaluate(revision, 30, 60, 24);

        Assert.False(decision.Applied);
        Assert.Equal(PolicyRejectionCodes.InvalidRevision, decision.RejectionCode);
        Assert.Same(CollectionPolicy.LocalDefault, decision.Effective);
    }

    [Fact]
    public void Les_codes_de_refus_respectent_la_longueur_du_contrat()
    {
        Assert.All(
            [PolicyRejectionCodes.IntervalOutOfBounds, PolicyRejectionCodes.StaleRevision, PolicyRejectionCodes.InvalidRevision],
            code => Assert.InRange(code.Length, 1, 64));
    }
}
