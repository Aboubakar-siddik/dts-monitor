using DtsMonitor.Agent.Application.Collection;
using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Tests;

public sealed class MeasurementCollectionRunnerTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    private static DelegateCollector Healthy(string name) =>
        new(name, context => [Observation.Valid(Metric.CpuUsage, name, context.MeasuredAt, 10)]);

    [Fact]
    public async Task Les_observations_de_tous_les_collecteurs_sont_regroupees()
    {
        var runner = new MeasurementCollectionRunner([Healthy("a"), Healthy("b")], new ManualTimeProvider(), Budget);

        var result = await runner.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Observations.Count);
        Assert.Empty(result.Failures);
        Assert.All(result.Observations, o => Assert.Equal(Contexts.Moment, o.MeasuredAt));
    }

    [Fact]
    public async Task L_echec_d_un_collecteur_n_empeche_pas_les_autres()
    {
        var failing = new DelegateCollector("instable", _ => throw new InvalidOperationException("panne"));
        var runner = new MeasurementCollectionRunner([failing, Healthy("sain")], new ManualTimeProvider(), Budget);

        var result = await runner.RunAsync(TestContext.Current.CancellationToken);

        Assert.Single(result.Observations);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("instable", failure.Collector);
    }

    [Fact]
    public async Task Un_collecteur_bloque_est_signale_puis_n_est_pas_relance_tant_qu_il_n_a_pas_fini()
    {
        using var release = new ManualResetEventSlim(false);
        var blocked = new DelegateCollector("bloque", _ =>
        {
            release.Wait(TimeSpan.FromSeconds(30));
            return [];
        });
        var runner = new MeasurementCollectionRunner([blocked, Healthy("sain")], TimeProvider.System, TimeSpan.FromMilliseconds(200));

        var first = await runner.RunAsync(TestContext.Current.CancellationToken);
        var second = await runner.RunAsync(TestContext.Current.CancellationToken);

        Assert.Contains(first.Failures, f => f.Collector == "bloque" && f.Reason.Contains("dépassé", StringComparison.Ordinal));
        Assert.Contains(second.Failures, f => f.Collector == "bloque" && f.Reason.Contains("toujours en cours", StringComparison.Ordinal));
        Assert.Single(first.Observations);
        Assert.Single(second.Observations);
        Assert.Equal(1, blocked.Calls);

        release.Set();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var third = await runner.RunAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(third.Failures, f => f.Collector == "bloque");
        Assert.Equal(2, blocked.Calls);
    }

    [Fact]
    public void Deux_collecteurs_de_meme_nom_sont_refuses()
    {
        Assert.Throws<ArgumentException>(() =>
            new MeasurementCollectionRunner([Healthy("a"), Healthy("a")], new ManualTimeProvider(), Budget));
    }

    [Fact]
    public async Task Chaque_collecte_utilise_l_heure_courante()
    {
        var time = new ManualTimeProvider();
        var runner = new MeasurementCollectionRunner([Healthy("a")], time, Budget);
        await runner.RunAsync(TestContext.Current.CancellationToken);
        time.Advance(TimeSpan.FromSeconds(60));

        var result = await runner.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Contexts.Moment.AddSeconds(60), Assert.Single(result.Observations).MeasuredAt);
    }
}
