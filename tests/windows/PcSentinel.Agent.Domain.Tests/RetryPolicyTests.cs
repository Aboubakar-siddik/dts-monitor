using PcSentinel.Agent.Domain.Delivery;

namespace PcSentinel.Agent.Domain.Tests;

public sealed class RetryPolicyTests
{
    [Theory]
    [InlineData(1, 0.0, 2.5)]
    [InlineData(1, 0.999999, 5.0)]
    [InlineData(2, 0.0, 5.0)]
    [InlineData(3, 0.0, 10.0)]
    public void Le_delai_croit_de_facon_exponentielle_avec_une_part_aleatoire(int attempt, double sample, double expectedSeconds)
    {
        var policy = RetryPolicy.CreateDefault(() => sample);

        var delay = policy.NextDelay(attempt, null);

        Assert.Equal(expectedSeconds, delay.TotalSeconds, precision: 3);
    }

    [Fact]
    public void Le_delai_est_plafonne_meme_apres_de_nombreuses_tentatives()
    {
        var policy = RetryPolicy.CreateDefault(() => 0.999999);

        var delay = policy.NextDelay(1_000, null);

        Assert.True(delay <= TimeSpan.FromMinutes(15));
        Assert.True(delay >= TimeSpan.FromMinutes(7.5));
    }

    [Fact]
    public void Le_delai_demande_par_le_serveur_est_respecte_s_il_est_plus_long()
    {
        var policy = RetryPolicy.CreateDefault(() => 0);

        var delay = policy.NextDelay(1, TimeSpan.FromMinutes(2));

        Assert.Equal(TimeSpan.FromMinutes(2), delay);
    }

    [Fact]
    public void Le_delai_calcule_est_conserve_s_il_depasse_la_demande_du_serveur()
    {
        var policy = RetryPolicy.CreateDefault(() => 0);

        var delay = policy.NextDelay(5, TimeSpan.FromSeconds(1));

        Assert.Equal(TimeSpan.FromSeconds(40), delay);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.0)]
    [InlineData(double.NaN)]
    public void Une_source_aleatoire_hors_intervalle_est_refusee(double sample)
    {
        var policy = RetryPolicy.CreateDefault(() => sample);

        Assert.Throws<InvalidOperationException>(() => policy.NextDelay(1, null));
    }

    [Fact]
    public void Un_numero_de_tentative_invalide_est_refuse()
    {
        var policy = RetryPolicy.CreateDefault(() => 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => policy.NextDelay(0, null));
    }
}
