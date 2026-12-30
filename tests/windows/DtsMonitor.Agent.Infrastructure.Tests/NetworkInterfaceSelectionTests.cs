using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using DtsMonitor.Agent.Infrastructure.Collection;
using Flags = DtsMonitor.Agent.Infrastructure.Collection.NativeMethods.InterfaceFlags;

namespace DtsMonitor.Agent.Infrastructure.Tests;

public sealed class NetworkInterfaceSelectionTests
{
    // Indicateurs : 1 = carte matérielle, 2 = module de filtrage, 4 = connecteur présent.
    // Types : 6 = Ethernet, 71 = Wi-Fi, 24 = bouclage, 131 = tunnel. État 1 = actif, 2 = inactif.
    [Theory]
    [InlineData((byte)5, 1u, 71u, false, true)]
    [InlineData((byte)3, 1u, 71u, true, false)]
    [InlineData((byte)0, 1u, 6u, false, false)]
    [InlineData((byte)0, 1u, 6u, true, true)]
    [InlineData((byte)1, 2u, 6u, false, false)]
    [InlineData((byte)1, 1u, 24u, true, false)]
    [InlineData((byte)1, 1u, 131u, true, false)]
    public void La_selection_exclut_filtres_bouclage_tunnels_et_par_defaut_les_cartes_virtuelles(
        byte flags, uint operStatus, uint type, bool includeVirtual, bool expected)
    {
        Assert.Equal(expected, WindowsNetworkCounterSource.IsMeasured((Flags)flags, operStatus, type, includeVirtual));
    }

    [Fact]
    public void La_structure_native_a_la_taille_documentee()
    {
        Assert.Equal(1352, Marshal.SizeOf<NativeMethods.MibIfRow2>());
        unsafe
        {
            Assert.Equal(1352, sizeof(NativeMethods.MibIfRow2));
        }
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void La_lecture_native_concorde_avec_les_statistiques_de_dotnet()
    {
        var reference = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up)
            .ToDictionary(item => Guid.Parse(item.Id), item => item.GetIPStatistics());

        var rows = WindowsNetworkCounterSource.ReadRows();

        Assert.NotEmpty(rows);
        foreach (var row in rows.Where(item => reference.ContainsKey(Guid.Parse(item.Id))))
        {
            var stats = reference[Guid.Parse(row.Id)];
            var expectedName = NetworkInterface.GetAllNetworkInterfaces().Single(item => Guid.Parse(item.Id) == Guid.Parse(row.Id)).Name;
            Assert.Equal(expectedName, row.Alias);
            Assert.True(row.InOctets >= stats.BytesReceived, $"{row.Alias} : compteur reçu incohérent.");
            Assert.True(row.OutOctets >= stats.BytesSent, $"{row.Alias} : compteur émis incohérent.");
        }
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void Aucune_interface_mesuree_n_est_un_module_de_filtrage()
    {
        var measured = new WindowsNetworkCounterSource(includeVirtualAdapters: true).ReadActiveInterfaces();
        var filters = WindowsNetworkCounterSource.ReadRows()
            .Where(row => row.Flags.HasFlag(Flags.FilterInterface))
            .Select(row => row.Id)
            .ToHashSet();

        Assert.DoesNotContain(measured, item => filters.Contains(item.InterfaceId));
        Assert.Equal(measured.Count, measured.Select(item => item.InterfaceId).Distinct().Count());
    }
}
