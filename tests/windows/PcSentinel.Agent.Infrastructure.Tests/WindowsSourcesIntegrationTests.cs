using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Domain.Observations;
using PcSentinel.Agent.Infrastructure.Collection;

namespace PcSentinel.Agent.Infrastructure.Tests;

/// <summary>Lectures réelles sur le poste Windows qui exécute les tests (valeurs vérifiées par plausibilité).</summary>
[Trait("Category", "Windows")]
public sealed class WindowsSourcesIntegrationTests
{
    [Fact]
    public async Task La_charge_CPU_reelle_est_un_pourcentage_apres_deux_echantillons()
    {
        var collector = new CpuUsageCollector(new WindowsSystemTimesSource());
        var start = Context();
        collector.Collect(start);
        await Task.Delay(1_000, TestContext.Current.CancellationToken);

        var observation = Assert.Single(collector.Collect(Context()));

        Assert.Equal(ObservationQuality.Valid, observation.Quality);
        Assert.InRange(observation.Value!.Value, 0, 100);
    }

    [Fact]
    public void La_memoire_reelle_est_coherente()
    {
        var status = new WindowsMemoryStatusSource().Read();

        Assert.True(status.TotalBytes >= 1UL << 30, "Moins de 1 Gio de mémoire physique détectée.");
        Assert.InRange(status.AvailableBytes, 1UL, status.TotalBytes);
    }

    [Fact]
    public void Le_volume_systeme_est_mesure()
    {
        var systemDrive = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');

        var volume = new WindowsVolumeSource().ReadFixedVolumes().Single(v => v.Name == systemDrive);

        Assert.Equal(ObservationQuality.Valid, volume.Quality);
        Assert.InRange(volume.FreeBytes!.Value, 0, volume.TotalBytes!.Value);
    }

    [Fact]
    public async Task Les_debits_reels_sont_positifs_ou_nuls()
    {
        var collector = new NetworkThroughputCollector(new WindowsNetworkCounterSource());
        collector.Collect(Context());
        await Task.Delay(1_000, TestContext.Current.CancellationToken);

        var observations = collector.Collect(Context());

        Assert.All(observations.Where(o => o.Quality == ObservationQuality.Valid), o => Assert.True(o.Value >= 0));
        Assert.All(observations, o => Assert.NotEqual(ObservationQuality.Error, o.Quality));
    }

    [Fact]
    public async Task Une_collecte_complete_reelle_reste_dans_son_budget()
    {
        var runner = new MeasurementCollectionRunner(
            [
                new CpuUsageCollector(new WindowsSystemTimesSource()),
                new MemoryCollector(new WindowsMemoryStatusSource()),
                new VolumeCollector(new WindowsVolumeSource()),
                new NetworkThroughputCollector(new WindowsNetworkCounterSource()),
            ],
            TimeProvider.System,
            TimeSpan.FromSeconds(2));

        var result = await runner.RunAsync(TestContext.Current.CancellationToken);

        Assert.Empty(result.Failures);
        Assert.Contains(result.Observations, o => o.Metric == Metric.MemoryUsed && o.Quality == ObservationQuality.Valid);
        Assert.Contains(result.Observations, o => o.Metric == Metric.CpuUsage && o.Quality == ObservationQuality.Warming);
    }

    private static CollectionContext Context() =>
        new(DateTimeOffset.UtcNow, TimeProvider.System.GetTimestamp(), TimeProvider.System.TimestampFrequency);
}
