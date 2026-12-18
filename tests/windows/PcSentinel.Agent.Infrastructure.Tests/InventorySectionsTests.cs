using System.Text.Json;
using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Domain.Inventory;
using PcSentinel.Agent.Infrastructure.Inventory;
using PcSentinel.Agent.Infrastructure.Transport;
using PcSentinel.Contracts.Agent;
using Entry = PcSentinel.Agent.Infrastructure.Inventory.SoftwareSection.SoftwareEntry;
using DomainHealth = PcSentinel.Agent.Domain.Inventory.InventoryHealth;
using DomainKind = PcSentinel.Agent.Domain.Inventory.InventoryItemKind;
using DomainCoverage = PcSentinel.Agent.Domain.Inventory.InventoryCoverage;

namespace PcSentinel.Agent.Infrastructure.Tests;

public sealed class InventorySectionsTests
{
    private static readonly DateTimeOffset Moment = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Les_composants_systeme_mises_a_jour_et_doublons_sont_exclus_des_logiciels()
    {
        Entry[] entries =
        [
            new("Application A", "1.0", "Editeur", false, null, null, "x64"),
            new("Application A", "1.0", "Editeur", false, null, null, "x86"),
            new("Application A", "2.0", "Editeur", false, null, null, "x64"),
            new("Composant système", "1.0", "Microsoft", true, null, null, "x64"),
            new("Correctif KB000001", null, "Microsoft", false, "Office", null, "x64"),
            new("Mise à jour", null, "Microsoft", false, null, "Update", "x64"),
            new("   ", "1.0", null, false, null, null, "x64"),
        ];

        var selected = SoftwareSection.Select(entries).ToArray();

        Assert.Equal(2, selected.Length);
        Assert.All(selected, entry => Assert.Equal("Application A", entry.Name));
    }

    [Theory]
    [InlineData(4L, 17L, 0L, "SSD", "NVMe", DomainHealth.Normal)]
    [InlineData(3L, 11L, 1L, "HDD", "SATA", DomainHealth.Degraded)]
    [InlineData(0L, 7L, 2L, null, "USB", DomainHealth.Critical)]
    public void Les_codes_du_service_de_stockage_sont_traduits(long media, long bus, long health, string? expectedMedia, string? expectedBus, DomainHealth expectedHealth)
    {
        var (mediaType, busType, healthStatus) = DiskSection.Describe(media, bus, health);

        Assert.Equal(expectedMedia, mediaType);
        Assert.Equal(expectedBus, busType);
        Assert.Equal(expectedHealth, healthStatus);
    }

    // Indicateurs : 1 = carte matérielle, 2 = module de filtrage. États : 1 actif, 2 inactif, 6 non présent, 7 couche inférieure inactive.
    [Theory]
    [InlineData((byte)1, 1u, 71u, true)]
    [InlineData((byte)1, 2u, 6u, true)]
    [InlineData((byte)1, 7u, 243u, true)]
    [InlineData((byte)0, 1u, 6u, true)]
    [InlineData((byte)1, 6u, 243u, false)]
    [InlineData((byte)3, 1u, 71u, false)]
    [InlineData((byte)0, 1u, 24u, false)]
    [InlineData((byte)0, 1u, 131u, false)]
    public void L_inventaire_reseau_exclut_filtres_bouclage_tunnels_et_interfaces_absentes(byte flags, uint operStatus, uint type, bool expected)
    {
        Assert.Equal(expected, NetworkSection.IsInventoried((Collection.NativeMethods.InterfaceFlags)flags, operStatus, type));
    }

    [Fact]
    public void Un_code_de_sante_inconnu_ne_devient_pas_un_etat_normal()
    {
        Assert.Null(DiskSection.Describe(null, null, 99).Health);
    }

    [Fact]
    public void Un_lot_d_inventaire_est_serialise_selon_le_contrat()
    {
        var snapshot = new InventorySnapshot(Moment, DomainCoverage.Partial, "POSTE-01",
        [
            InventoryItem.Create(DomainKind.Disk, "SSD", capacityBytes: 256_060_514_304, health: DomainHealth.Normal, attributes: [new("disk.mediaType", "SSD")])!,
            InventoryItem.Create(DomainKind.Network, "Wi-Fi", mac: "001122334455", addresses: ["192.168.1.25"])!,
        ]);

        var request = AgentContractMapper.ToRequest([new InventoryBatch(BatchId.New(), 7, Moment, snapshot)]);
        var json = JsonSerializer.Serialize(request, AgentJsonContext.Default.BatchRequestDto);

        Assert.Contains("\"kind\":\"inventory\"", json, StringComparison.Ordinal);
        Assert.Contains("\"coverage\":\"partial\"", json, StringComparison.Ordinal);
        Assert.Contains("\"capacityBytes\":\"256060514304\"", json, StringComparison.Ordinal);
        Assert.Contains("\"mac\":\"00-11-22-33-44-55\"", json, StringComparison.Ordinal);
        Assert.Contains("\"health\":\"normal\"", json, StringComparison.Ordinal);
        Assert.Contains("\"attributes\":{\"disk.mediaType\":\"SSD\"}", json, StringComparison.Ordinal);
        Assert.Contains("\"hostName\":\"POSTE-01\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"attributes\":{}", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public async Task L_inventaire_reel_du_poste_est_complet_et_plausible()
    {
        var collector = new InventoryCollector(
            [new SystemSection(), new BoardSection(), new ProcessorSection(), new MemorySection(), new GraphicsSection(), new DiskSection(), new VolumeSection(), new NetworkSection(), new SoftwareSection()],
            new HostNameSource(),
            TimeProvider.System,
            TimeSpan.FromSeconds(30));

        var result = await collector.CollectAsync(TestContext.Current.CancellationToken);
        var items = result.Snapshot.Items;

        Assert.True(result.Snapshot.Coverage == DomainCoverage.Complete, string.Join(" ; ", result.Sections.Where(s => s.Failure is not null).Select(s => $"{s.Section} : {s.Failure}")));
        Assert.False(string.IsNullOrWhiteSpace(result.Snapshot.HostName));
        Assert.Contains(items, item => item.Kind == DomainKind.System && item.Label.Contains("Windows", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(items, item => item.Kind == DomainKind.Cpu && item.Attributes.ContainsKey("cpu.cores"));
        Assert.Contains(items, item => item.Kind == DomainKind.Volume && item.Label == Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'));
        Assert.Contains(items, item => item.Kind == DomainKind.Disk && item.CapacityBytes > 0);
        Assert.Contains(items, item => item.Kind == DomainKind.Network && item.Mac is not null);
        Assert.True(items.Count(item => item.Kind == DomainKind.Software) >= 5);

        var physical = items.Single(item => item.Kind == DomainKind.System && item.CapacityBytes is not null).CapacityBytes!.Value;
        var modules = items.Where(item => item.Kind == DomainKind.Memory).Sum(item => item.CapacityBytes ?? 0);
        Assert.InRange(physical, (long)(modules * 0.85), modules);
    }
}
