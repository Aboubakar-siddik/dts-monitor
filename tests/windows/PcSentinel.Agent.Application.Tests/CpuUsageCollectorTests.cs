using System.ComponentModel;
using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Application.Tests;

public sealed class CpuUsageCollectorTests
{
    [Fact]
    public void La_premiere_collecte_est_en_preparation_et_non_un_zero()
    {
        var collector = new CpuUsageCollector(new ScriptedTimesSource(new CpuTimesSample(100, 200, 100)));

        var observation = Assert.Single(collector.Collect(Contexts.At(0)));

        Assert.Equal(ObservationQuality.Warming, observation.Quality);
        Assert.Null(observation.Value);
    }

    [Fact]
    public void La_charge_est_calculee_sur_l_intervalle_entre_deux_collectes()
    {
        // Intervalle : noyau +600 (dont 300 d'inactivité), utilisateur +600 -> total 1200, inactivité 300 -> 75 %.
        var collector = new CpuUsageCollector(new ScriptedTimesSource(
            new CpuTimesSample(1_000, 2_000, 1_000),
            new CpuTimesSample(1_300, 2_600, 1_600)));
        collector.Collect(Contexts.At(0));

        var observation = Assert.Single(collector.Collect(Contexts.At(60)));

        Assert.Equal(ObservationQuality.Valid, observation.Quality);
        Assert.Equal(75, observation.Value);
        Assert.Equal(Contexts.At(60).MeasuredAt, observation.MeasuredAt);
    }

    [Fact]
    public void Un_processeur_entierement_inactif_donne_un_vrai_zero()
    {
        var collector = new CpuUsageCollector(new ScriptedTimesSource(
            new CpuTimesSample(0, 0, 0),
            new CpuTimesSample(500, 500, 0)));
        collector.Collect(Contexts.At(0));

        var observation = Assert.Single(collector.Collect(Contexts.At(60)));

        Assert.Equal(ObservationQuality.Valid, observation.Quality);
        Assert.Equal(0, observation.Value);
    }

    [Theory]
    [InlineData(1_000, 2_000, 1_000)]
    [InlineData(500, 1_500, 900)]
    public void Des_compteurs_immobiles_ou_en_recul_donnent_une_mesure_en_preparation(long idle, long kernel, long user)
    {
        var collector = new CpuUsageCollector(new ScriptedTimesSource(
            new CpuTimesSample(1_000, 2_000, 1_000),
            new CpuTimesSample(idle, kernel, user)));
        collector.Collect(Contexts.At(0));

        var observation = Assert.Single(collector.Collect(Contexts.At(60)));

        Assert.Equal(ObservationQuality.Warming, observation.Quality);
    }

    [Fact]
    public void Apres_une_incoherence_la_mesure_suivante_repart_de_la_nouvelle_reference()
    {
        var collector = new CpuUsageCollector(new ScriptedTimesSource(
            new CpuTimesSample(1_000, 2_000, 1_000),
            new CpuTimesSample(10, 20, 10),
            new CpuTimesSample(60, 120, 60)));
        collector.Collect(Contexts.At(0));
        collector.Collect(Contexts.At(60));

        var observation = Assert.Single(collector.Collect(Contexts.At(120)));

        Assert.Equal(66.67, observation.Value);
    }

    [Fact]
    public void Un_acces_refuse_est_signale_comme_tel()
    {
        var collector = new CpuUsageCollector(new ScriptedTimesSource(new UnauthorizedAccessException()));

        var observation = Assert.Single(collector.Collect(Contexts.At(0)));

        Assert.Equal(ObservationQuality.Denied, observation.Quality);
    }

    [Fact]
    public void Une_erreur_systeme_est_signalee_et_reinitialise_la_reference()
    {
        var collector = new CpuUsageCollector(new ScriptedTimesSource(
            new CpuTimesSample(0, 0, 0),
            new Win32Exception(5),
            new CpuTimesSample(500, 1_000, 0)));
        collector.Collect(Contexts.At(0));

        Assert.Equal(ObservationQuality.Error, Assert.Single(collector.Collect(Contexts.At(60))).Quality);
        Assert.Equal(ObservationQuality.Warming, Assert.Single(collector.Collect(Contexts.At(120))).Quality);
    }
}
