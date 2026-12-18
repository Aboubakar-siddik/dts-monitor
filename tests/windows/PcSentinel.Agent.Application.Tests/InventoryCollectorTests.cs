using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Domain.Inventory;

namespace PcSentinel.Agent.Application.Tests;

public sealed class InventoryCollectorTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    private sealed class Section(string name, Func<IReadOnlyList<InventoryItem>> read) : IInventorySection
    {
        public string Name => name;

        public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken) => read();
    }

    private sealed class HostName(Func<string?> read) : IHostNameSource
    {
        public string? Read() => read();
    }

    private static Section Items(string name, params string[] labels) =>
        new(name, () => labels.Select(label => InventoryItem.Create(InventoryItemKind.Software, label)!).ToArray());

    [Fact]
    public async Task Un_releve_dont_toutes_les_sections_sont_lues_est_complet()
    {
        var collector = new InventoryCollector([Items("cpu", "Processeur"), Items("software", "A", "B")], new HostName(() => "POSTE-01"), new ManualTimeProvider(), Budget);

        var result = await collector.CollectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(InventoryCoverage.Complete, result.Snapshot.Coverage);
        Assert.Equal(3, result.Snapshot.Items.Count);
        Assert.Equal("POSTE-01", result.Snapshot.HostName);
        Assert.All(result.Sections, section => Assert.Null(section.Failure));
        Assert.Equal(Contexts.Moment, result.Snapshot.ObservedAt);
    }

    [Fact]
    public async Task Une_section_en_echec_rend_le_releve_partiel_sans_perdre_les_autres()
    {
        var collector = new InventoryCollector(
            [Items("cpu", "Processeur"), new Section("disk", () => throw new UnauthorizedAccessException())],
            new HostName(() => "POSTE-01"),
            new ManualTimeProvider(),
            Budget);

        var result = await collector.CollectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(InventoryCoverage.Partial, result.Snapshot.Coverage);
        Assert.Single(result.Snapshot.Items);
        Assert.Equal("Accès refusé.", result.Sections.Single(section => section.Section == "disk").Failure);
    }

    [Fact]
    public async Task Une_section_trop_lente_rend_le_releve_partiel()
    {
        using var release = new ManualResetEventSlim(false);
        var slow = new Section("software", () =>
        {
            release.Wait(TimeSpan.FromSeconds(30));
            return [];
        });
        var collector = new InventoryCollector([Items("cpu", "Processeur"), slow], new HostName(() => null), TimeProvider.System, TimeSpan.FromMilliseconds(200));

        var result = await collector.CollectAsync(TestContext.Current.CancellationToken);
        release.Set();

        Assert.Equal(InventoryCoverage.Partial, result.Snapshot.Coverage);
        Assert.Contains("dépassé", result.Sections.Single(section => section.Section == "software").Failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Les_elements_au_dela_de_la_limite_du_contrat_sont_ecartes_et_signales()
    {
        var labels = Enumerable.Range(0, InventorySnapshot.MaxItems + 10).Select(i => $"Logiciel {i}").ToArray();
        var collector = new InventoryCollector([Items("software", labels)], new HostName(() => null), new ManualTimeProvider(), Budget);

        var result = await collector.CollectAsync(TestContext.Current.CancellationToken);

        Assert.Equal(InventorySnapshot.MaxItems, result.Snapshot.Items.Count);
        Assert.Equal(InventoryCoverage.Partial, result.Snapshot.Coverage);
        Assert.Contains("10 élément(s) écarté(s)", result.Sections.Single().Failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_nom_de_poste_illisible_rend_le_releve_partiel()
    {
        var collector = new InventoryCollector([Items("cpu", "Processeur")], new HostName(() => throw new InvalidOperationException()), new ManualTimeProvider(), Budget);

        var result = await collector.CollectAsync(TestContext.Current.CancellationToken);

        Assert.Null(result.Snapshot.HostName);
        Assert.Equal(InventoryCoverage.Partial, result.Snapshot.Coverage);
    }
}
