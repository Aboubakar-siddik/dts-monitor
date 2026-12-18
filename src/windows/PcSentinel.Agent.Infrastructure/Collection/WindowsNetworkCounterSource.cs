using System.ComponentModel;
using System.Runtime.InteropServices;
using PcSentinel.Agent.Application.Collection;

namespace PcSentinel.Agent.Infrastructure.Collection;

/// <summary>
/// Compteurs cumulés des interfaces actives, lus par GetIfTable2. Les modules de filtrage (pare-feu, QoS,
/// capture de paquets), qui dupliquent la circulation d'une carte réelle, sont toujours exclus. Par défaut,
/// seules les cartes matérielles sont mesurées ; les cartes virtuelles peuvent être incluses explicitement.
/// </summary>
/// <param name="includeVirtualAdapters">Inclure les cartes virtuelles (machines virtuelles, WSL, VPN).</param>
public sealed class WindowsNetworkCounterSource(bool includeVirtualAdapters = false) : INetworkCounterSource
{
    private const uint OperStatusUp = 1;
    private const uint TypeSoftwareLoopback = 24;
    private const uint TypeTunnel = 131;

    /// <inheritdoc />
    public IReadOnlyList<NetworkCounters> ReadActiveInterfaces() =>
        ReadRows()
            .Where(row => IsMeasured(row.Flags, row.OperStatus, row.Type, includeVirtualAdapters))
            .Select(row => new NetworkCounters(row.Id, row.Alias, row.InOctets, row.OutOctets))
            .ToArray();

    /// <summary>Règle de sélection, exposée pour les tests.</summary>
    internal static bool IsMeasured(NativeMethods.InterfaceFlags flags, uint operStatus, uint type, bool includeVirtual) =>
        operStatus == OperStatusUp
        && type is not TypeSoftwareLoopback and not TypeTunnel
        && !flags.HasFlag(NativeMethods.InterfaceFlags.FilterInterface)
        && (includeVirtual || flags.HasFlag(NativeMethods.InterfaceFlags.HardwareInterface));

    /// <summary>Toutes les lignes de la table des interfaces, sans filtrage.</summary>
    internal static unsafe IReadOnlyList<InterfaceRow> ReadRows()
    {
        var status = NativeMethods.GetIfTable2(out var table);
        if (status != 0)
        {
            throw new Win32Exception((int)status);
        }

        try
        {
            var count = (int)(uint)Marshal.ReadInt32(table);
            var rowSize = sizeof(NativeMethods.MibIfRow2);
            var rows = new List<InterfaceRow>(count);
            for (var index = 0; index < count; index++)
            {
                // Lecture directe de la mémoire native : les noms restent en UTF-16, sans conversion par le marshaleur.
                var row = (NativeMethods.MibIfRow2*)(table + 8 + (index * rowSize));
                rows.Add(new InterfaceRow(
                    row->InterfaceGuid.ToString("B"),
                    new string(row->Alias),
                    row->Flags,
                    row->OperStatus,
                    row->Type,
                    (long)Math.Min(row->InOctets, long.MaxValue),
                    (long)Math.Min(row->OutOctets, long.MaxValue)));
            }

            return rows;
        }
        finally
        {
            NativeMethods.FreeMibTable(table);
        }
    }

    /// <summary>Ligne simplifiée de la table des interfaces.</summary>
    internal readonly record struct InterfaceRow(
        string Id,
        string Alias,
        NativeMethods.InterfaceFlags Flags,
        uint OperStatus,
        uint Type,
        long InOctets,
        long OutOctets);
}
