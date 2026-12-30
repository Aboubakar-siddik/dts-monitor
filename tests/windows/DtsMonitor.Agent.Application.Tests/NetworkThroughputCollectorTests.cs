using DtsMonitor.Agent.Application.Collection;
using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Tests;

public sealed class NetworkThroughputCollectorTests
{
    private static NetworkCounters WiFi(long received, long sent) => new("wifi-id", "Wi-Fi", received, sent);

    [Fact]
    public void La_premiere_collecte_d_une_interface_est_en_preparation()
    {
        var collector = new NetworkThroughputCollector(new ScriptedNetworkSource([WiFi(1_000, 500)]));

        var observations = collector.Collect(Contexts.At(0));

        Assert.Equal(2, observations.Count);
        Assert.All(observations, o => Assert.Equal(ObservationQuality.Warming, o.Quality));
    }

    [Fact]
    public void Les_debits_sont_calcules_sur_l_horloge_monotone()
    {
        var collector = new NetworkThroughputCollector(new ScriptedNetworkSource(
            [WiFi(1_000, 500)],
            [WiFi(61_000, 3_500)]));
        collector.Collect(Contexts.At(0));

        var observations = collector.Collect(Contexts.At(60));

        Assert.Equal(1_000, observations.Single(o => o.Metric == Metric.NetworkReceived).Value);
        Assert.Equal(50, observations.Single(o => o.Metric == Metric.NetworkSent).Value);
        Assert.All(observations, o => Assert.Equal("Wi-Fi", o.Component));
    }

    [Fact]
    public void Un_compteur_remis_a_zero_ne_produit_pas_de_debit_negatif()
    {
        var collector = new NetworkThroughputCollector(new ScriptedNetworkSource(
            [WiFi(1_000_000, 500_000)],
            [WiFi(2_000, 1_000)],
            [WiFi(8_000, 4_000)]));
        collector.Collect(Contexts.At(0));

        Assert.All(collector.Collect(Contexts.At(60)), o => Assert.Equal(ObservationQuality.Warming, o.Quality));
        Assert.Equal(100, collector.Collect(Contexts.At(120)).Single(o => o.Metric == Metric.NetworkReceived).Value);
    }

    [Fact]
    public void Une_duree_nulle_ne_produit_pas_de_debit_infini()
    {
        var collector = new NetworkThroughputCollector(new ScriptedNetworkSource([WiFi(0, 0)], [WiFi(10, 10)]));
        collector.Collect(Contexts.At(5));

        Assert.All(collector.Collect(Contexts.At(5)), o => Assert.Equal(ObservationQuality.Warming, o.Quality));
    }

    [Fact]
    public void Une_interface_disparue_puis_revenue_repart_en_preparation()
    {
        var collector = new NetworkThroughputCollector(new ScriptedNetworkSource(
            [WiFi(0, 0)],
            [],
            [WiFi(5_000, 5_000)]));
        collector.Collect(Contexts.At(0));

        Assert.Empty(collector.Collect(Contexts.At(60)));
        Assert.All(collector.Collect(Contexts.At(120)), o => Assert.Equal(ObservationQuality.Warming, o.Quality));
    }

    [Fact]
    public void Plusieurs_interfaces_sont_mesurees_separement()
    {
        var ethernet = new NetworkCounters("eth-id", "Ethernet", 0, 0);
        var collector = new NetworkThroughputCollector(new ScriptedNetworkSource(
            [WiFi(0, 0), ethernet],
            [WiFi(600, 0), ethernet with { BytesReceived = 6_000 }]));
        collector.Collect(Contexts.At(0));

        var observations = collector.Collect(Contexts.At(60));

        Assert.Equal(10, observations.Single(o => o.Component == "Wi-Fi" && o.Metric == Metric.NetworkReceived).Value);
        Assert.Equal(100, observations.Single(o => o.Component == "Ethernet" && o.Metric == Metric.NetworkReceived).Value);
    }
}
