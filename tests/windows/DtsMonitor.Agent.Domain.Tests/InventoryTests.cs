using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Inventory;

namespace DtsMonitor.Agent.Domain.Tests;

public sealed class InventoryTests
{
    [Theory]
    [InlineData("To be filled by O.E.M.")]
    [InlineData("Default string")]
    [InlineData("System Serial Number")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("00000000")]
    [InlineData("FFFFFFFF")]
    public void Une_valeur_generique_de_fabricant_est_consideree_comme_absente(string serial)
    {
        var item = InventoryItem.Create(InventoryItemKind.System, "Latitude 5490", serial: serial);

        Assert.NotNull(item);
        Assert.Null(item.Serial);
    }

    [Fact]
    public void Un_element_sans_libelle_n_est_pas_cree()
    {
        Assert.Null(InventoryItem.Create(InventoryItemKind.Software, "   "));
        Assert.Null(InventoryItem.Create(InventoryItemKind.System, "To be filled by O.E.M."));
    }

    [Fact]
    public void Les_espaces_superflus_sont_retires_et_les_longueurs_limitees()
    {
        var item = InventoryItem.Create(InventoryItemKind.Cpu, "  Intel(R)   Core(TM)  i7-8565U  ", manufacturer: new string('m', 300))!;

        Assert.Equal("Intel(R) Core(TM) i7-8565U", item.Label);
        Assert.Equal(InventoryItem.MaxFieldLength, item.Manufacturer!.Length);
    }

    [Theory]
    [InlineData("001122334455", "00-11-22-33-44-55")]
    [InlineData("00:11:22:aa:bb:cc", "00-11-22-AA-BB-CC")]
    [InlineData("000000000000", null)]
    [InlineData("0011", null)]
    public void L_adresse_materielle_est_normalisee(string raw, string? expected)
    {
        Assert.Equal(expected, InventoryItem.Create(InventoryItemKind.Network, "Wi-Fi", mac: raw)!.Mac);
    }

    [Fact]
    public void Une_capacite_nulle_ou_negative_est_ignoree()
    {
        Assert.Null(InventoryItem.Create(InventoryItemKind.Disk, "Disque", capacityBytes: 0)!.CapacityBytes);
        Assert.Null(InventoryItem.Create(InventoryItemKind.Disk, "Disque", capacityBytes: -5)!.CapacityBytes);
    }

    [Fact]
    public void Les_adresses_sont_dedoublonnees_et_limitees()
    {
        var addresses = Enumerable.Range(0, 50).Select(i => $"10.0.0.{i}").Append("10.0.0.1");

        var item = InventoryItem.Create(InventoryItemKind.Network, "Ethernet", addresses: addresses)!;

        Assert.Equal(InventoryItem.MaxAddresses, item.Addresses.Count);
        Assert.Equal(item.Addresses.Count, item.Addresses.Distinct().Count());
    }

    [Fact]
    public void Seuls_les_attributs_bien_nommes_et_renseignes_sont_conserves()
    {
        var item = InventoryItem.Create(InventoryItemKind.Cpu, "Processeur", attributes:
        [
            new("cpu.cores", "4"),
            new("cpu.logicalProcessors", "8"),
            new("cle invalide", "x"),
            new("cpu.empty", "  "),
        ])!;

        Assert.Equal(["cpu.cores", "cpu.logicalProcessors"], item.Attributes.Keys);
    }

    [Fact]
    public void L_empreinte_ne_depend_ni_de_l_ordre_ni_de_la_date_du_releve()
    {
        var cpu = InventoryItem.Create(InventoryItemKind.Cpu, "Processeur")!;
        var disk = InventoryItem.Create(InventoryItemKind.Disk, "SSD", capacityBytes: 256)!;

        var first = new InventorySnapshot(TestMoments.Now, InventoryCoverage.Complete, "POSTE-01", [cpu, disk]);
        var second = new InventorySnapshot(TestMoments.Now.AddHours(24), InventoryCoverage.Complete, "POSTE-01", [disk, cpu]);

        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(first.Items.Select(i => i.Label), second.Items.Select(i => i.Label));
    }

    [Fact]
    public void L_empreinte_change_quand_un_element_change()
    {
        var before = new InventorySnapshot(TestMoments.Now, InventoryCoverage.Complete, "POSTE-01",
            [InventoryItem.Create(InventoryItemKind.Software, "Application", version: "1.0")!]);
        var after = new InventorySnapshot(TestMoments.Now, InventoryCoverage.Complete, "POSTE-01",
            [InventoryItem.Create(InventoryItemKind.Software, "Application", version: "1.1")!]);

        Assert.NotEqual(before.Fingerprint, after.Fingerprint);
    }

    [Fact]
    public void L_empreinte_change_quand_la_couverture_change()
    {
        var items = new[] { InventoryItem.Create(InventoryItemKind.Cpu, "Processeur")! };

        Assert.NotEqual(
            new InventorySnapshot(TestMoments.Now, InventoryCoverage.Complete, null, items).Fingerprint,
            new InventorySnapshot(TestMoments.Now, InventoryCoverage.Partial, null, items).Fingerprint);
    }

    [Fact]
    public void Un_releve_trop_volumineux_est_refuse()
    {
        var items = Enumerable.Range(0, InventorySnapshot.MaxItems + 1)
            .Select(i => InventoryItem.Create(InventoryItemKind.Software, $"Logiciel {i}")!);

        Assert.Throws<ArgumentException>(() => new InventorySnapshot(TestMoments.Now, InventoryCoverage.Complete, null, items));
    }

    [Fact]
    public void Un_lot_d_inventaire_partage_les_regles_communes_des_lots()
    {
        var snapshot = new InventorySnapshot(TestMoments.Now, InventoryCoverage.Partial, null, []);

        Assert.Throws<ArgumentOutOfRangeException>(() => new InventoryBatch(BatchId.New(), 0, TestMoments.Now, snapshot));
        Assert.Equal(snapshot, new InventoryBatch(BatchId.New(), 1, TestMoments.Now, snapshot).Snapshot);
    }
}
