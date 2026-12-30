using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Domain.Tests;

public sealed class ObservationTests
{
    [Fact]
    public void Un_zero_reellement_mesure_reste_une_valeur_valide()
    {
        var observation = Observation.Valid(Metric.CpuUsage, "system", TestMoments.Now, 0);

        Assert.Equal(ObservationQuality.Valid, observation.Quality);
        Assert.Equal(0, observation.Value);
        Assert.Equal(MeasurementUnit.Percent, observation.Unit);
    }

    [Theory]
    [InlineData(ObservationQuality.Unsupported)]
    [InlineData(ObservationQuality.Denied)]
    [InlineData(ObservationQuality.Error)]
    [InlineData(ObservationQuality.Disabled)]
    [InlineData(ObservationQuality.Stale)]
    [InlineData(ObservationQuality.Warming)]
    public void Une_mesure_indisponible_ne_porte_jamais_de_valeur(ObservationQuality quality)
    {
        var observation = Observation.Unavailable(Metric.Temperature, "cpu0", TestMoments.Now, quality);

        Assert.Null(observation.Value);
        Assert.Equal(quality, observation.Quality);
    }

    [Fact]
    public void Une_mesure_indisponible_doit_preciser_sa_raison()
    {
        Assert.Throws<ArgumentException>(() =>
            Observation.Unavailable(Metric.Temperature, "cpu0", TestMoments.Now, ObservationQuality.Valid));
    }

    [Theory]
    [InlineData(Metric.CpuUsage, -0.1)]
    [InlineData(Metric.CpuUsage, 100.1)]
    [InlineData(Metric.GpuUsage, 250)]
    [InlineData(Metric.MemoryUsed, -1)]
    [InlineData(Metric.NetworkReceived, -5)]
    [InlineData(Metric.VolumeFree, double.NaN)]
    [InlineData(Metric.Temperature, double.PositiveInfinity)]
    public void Une_valeur_hors_bornes_ou_non_finie_est_refusee(Metric metric, double value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Observation.Valid(metric, "composant", TestMoments.Now, value));
    }

    [Theory]
    [InlineData(Metric.CpuUsage, MeasurementUnit.Percent)]
    [InlineData(Metric.GpuUsage, MeasurementUnit.Percent)]
    [InlineData(Metric.MemoryUsed, MeasurementUnit.Bytes)]
    [InlineData(Metric.MemoryAvailable, MeasurementUnit.Bytes)]
    [InlineData(Metric.VolumeFree, MeasurementUnit.Bytes)]
    [InlineData(Metric.NetworkReceived, MeasurementUnit.BytesPerSecond)]
    [InlineData(Metric.NetworkSent, MeasurementUnit.BytesPerSecond)]
    [InlineData(Metric.Temperature, MeasurementUnit.Celsius)]
    public void Chaque_indicateur_a_une_unite_imposee(Metric metric, MeasurementUnit expected)
    {
        Assert.Equal(expected, MetricCatalog.UnitOf(metric));
    }

    [Fact]
    public void Chaque_indicateur_defini_a_une_unite()
    {
        foreach (var metric in Enum.GetValues<Metric>())
        {
            Assert.True(Enum.IsDefined(MetricCatalog.UnitOf(metric)));
        }
    }

    [Fact]
    public void Une_date_non_UTC_est_refusee()
    {
        var parisTime = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(1));

        Assert.Throws<ArgumentException>(() => Observation.Valid(Metric.CpuUsage, "system", parisTime, 12));
    }

    [Fact]
    public void Une_date_absente_est_refusee()
    {
        Assert.Throws<ArgumentException>(() => Observation.Valid(Metric.CpuUsage, "system", default, 12));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Un_repere_de_composant_vide_est_refuse(string component)
    {
        Assert.Throws<ArgumentException>(() => Observation.Valid(Metric.VolumeFree, component, TestMoments.Now, 10));
    }

    [Fact]
    public void Un_repere_de_composant_trop_long_est_refuse()
    {
        var component = new string('x', Observation.MaxComponentLength + 1);

        Assert.Throws<ArgumentException>(() => Observation.Valid(Metric.VolumeFree, component, TestMoments.Now, 10));
    }

    [Fact]
    public void Le_repere_de_composant_est_normalise()
    {
        var observation = Observation.Valid(Metric.VolumeFree, "  C:  ", TestMoments.Now, 1024);

        Assert.Equal("C:", observation.Component);
    }

    [Fact]
    public void Deux_observations_identiques_sont_egales()
    {
        var first = Observation.Valid(Metric.MemoryUsed, "system", TestMoments.Now, 4096);
        var second = Observation.Valid(Metric.MemoryUsed, "system", TestMoments.Now, 4096);

        Assert.Equal(first, second);
    }
}
