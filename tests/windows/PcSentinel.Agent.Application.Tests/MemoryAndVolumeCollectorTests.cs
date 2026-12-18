using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Application.Tests;

public sealed class MemoryAndVolumeCollectorTests
{
    private const ulong SixteenGiB = 17_179_869_184;

    [Fact]
    public void La_memoire_utilisee_et_disponible_sont_coherentes()
    {
        var collector = new MemoryCollector(new StubMemorySource(() => new MemoryStatus(SixteenGiB, 4_294_967_296)));

        var observations = collector.Collect(Contexts.At(0));

        Assert.Equal(12_884_901_888, observations.Single(o => o.Metric == Metric.MemoryUsed).Value);
        Assert.Equal(4_294_967_296, observations.Single(o => o.Metric == Metric.MemoryAvailable).Value);
    }

    [Theory]
    [InlineData(0UL, 0UL)]
    [InlineData(1_000UL, 2_000UL)]
    public void Une_lecture_incoherente_de_la_memoire_est_signalee_en_erreur(ulong total, ulong available)
    {
        var collector = new MemoryCollector(new StubMemorySource(() => new MemoryStatus(total, available)));

        var observations = collector.Collect(Contexts.At(0));

        Assert.Equal(2, observations.Count);
        Assert.All(observations, o => Assert.Equal(ObservationQuality.Error, o.Quality));
        Assert.All(observations, o => Assert.Null(o.Value));
    }

    [Fact]
    public void Un_echec_de_lecture_de_la_memoire_ne_produit_aucune_valeur()
    {
        var collector = new MemoryCollector(new StubMemorySource(() => throw new UnauthorizedAccessException()));

        Assert.All(collector.Collect(Contexts.At(0)), o => Assert.Equal(ObservationQuality.Denied, o.Quality));
    }

    [Fact]
    public void Chaque_volume_lisible_produit_son_espace_libre()
    {
        var collector = new VolumeCollector(new StubVolumeSource(
            new VolumeReading("C:", 256_000_000_000, 50_000_000_000, ObservationQuality.Valid),
            new VolumeReading("D:", 1_000_000_000_000, 0, ObservationQuality.Valid)));

        var observations = collector.Collect(Contexts.At(0));

        Assert.Equal(50_000_000_000, observations.Single(o => o.Component == "C:").Value);
        Assert.Equal(0, observations.Single(o => o.Component == "D:").Value);
    }

    [Theory]
    [InlineData(ObservationQuality.Denied)]
    [InlineData(ObservationQuality.Stale)]
    [InlineData(ObservationQuality.Error)]
    public void Un_volume_illisible_n_est_jamais_compte_comme_vide(ObservationQuality quality)
    {
        var collector = new VolumeCollector(new StubVolumeSource(new VolumeReading("E:", null, null, quality)));

        var observation = Assert.Single(collector.Collect(Contexts.At(0)));

        Assert.Equal(quality, observation.Quality);
        Assert.Null(observation.Value);
    }

    [Fact]
    public void Une_lecture_declaree_valide_sans_espace_libre_est_une_erreur()
    {
        var collector = new VolumeCollector(new StubVolumeSource(new VolumeReading("F:", 100, null, ObservationQuality.Valid)));

        Assert.Equal(ObservationQuality.Error, Assert.Single(collector.Collect(Contexts.At(0))).Quality);
    }

    [Fact]
    public void Un_nom_trop_long_est_raccourci_aux_limites_du_contrat()
    {
        var collector = new VolumeCollector(new StubVolumeSource(new VolumeReading(new string('v', 150), 10, 5, ObservationQuality.Valid)));

        Assert.Equal(Observation.MaxComponentLength, Assert.Single(collector.Collect(Contexts.At(0))).Component.Length);
    }
}
