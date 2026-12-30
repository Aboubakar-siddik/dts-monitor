using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Collection;
using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Tests;

public sealed class RecentMeasurementsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 10, TimeSpan.Zero);

    [Fact]
    public void Garde_la_derniere_observation_et_une_valeur_par_minute()
    {
        var time = new FakeTimeProvider(Start);
        var recent = new RecentMeasurements(time);

        recent.Record([Observation.Valid(Metric.CpuUsage, "system", Start, 10)]);
        recent.Record([Observation.Valid(Metric.CpuUsage, "system", Start.AddSeconds(30), 20)]);
        time.Advance(TimeSpan.FromMinutes(1));
        recent.Record([Observation.Valid(Metric.CpuUsage, "system", Start.AddMinutes(1), 30)]);

        var series = Assert.Single(recent.Snapshot());
        Assert.Equal(30, series.Latest.Value);
        Assert.Equal([20d, 30d], series.History.Select(point => point.Value));
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero), series.History[0].Minute);
        Assert.Equal(Start, recent.CollectingSince);
    }

    [Fact]
    public void Une_mesure_indisponible_remplace_la_derniere_valeur_sans_entrer_dans_l_historique()
    {
        var time = new FakeTimeProvider(Start);
        var recent = new RecentMeasurements(time);

        recent.Record([Observation.Valid(Metric.CpuUsage, "system", Start, 10)]);
        recent.Record([Observation.Unavailable(Metric.CpuUsage, "system", Start.AddSeconds(5), ObservationQuality.Warming)]);

        var series = Assert.Single(recent.Snapshot());
        Assert.Equal(ObservationQuality.Warming, series.Latest.Quality);
        Assert.Null(series.Latest.Value);
        Assert.Equal([10d], series.History.Select(point => point.Value));
    }

    [Fact]
    public void L_historique_est_borne_a_60_minutes_et_une_serie_disparue_est_retiree()
    {
        var time = new FakeTimeProvider(Start);
        var recent = new RecentMeasurements(time);
        for (var minute = 0; minute < 90; minute++)
        {
            time.SetUtcNow(Start.AddMinutes(minute));
            recent.Record([Observation.Valid(Metric.MemoryUsed, "system", Start.AddMinutes(minute), 1_000 + minute)]);
        }

        recent.Record([Observation.Valid(Metric.NetworkReceived, "Wi-Fi", Start.AddMinutes(89), 5)]);
        var memory = recent.Snapshot().Single(series => series.Latest.Metric == Metric.MemoryUsed);
        Assert.InRange(memory.History.Count, 60, 61);
        Assert.True(memory.History[0].Minute >= Start.AddMinutes(89) - RecentMeasurements.Window - TimeSpan.FromMinutes(1));

        time.Advance(TimeSpan.FromMinutes(61));
        recent.Record([Observation.Valid(Metric.MemoryUsed, "system", time.GetUtcNow(), 2_000)]);
        Assert.DoesNotContain(recent.Snapshot(), series => series.Latest.Metric == Metric.NetworkReceived);
    }
}
