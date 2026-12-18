using System.Net.NetworkInformation;
using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Domain.Inventory;
using PcSentinel.Agent.Infrastructure.Collection;

namespace PcSentinel.Agent.Infrastructure.Inventory;

/// <summary>
/// Interfaces réseau matérielles et virtuelles présentes, connectées ou non, avec adresse matérielle, adresses IP,
/// passerelles et serveurs DNS. Sont exclus : modules de filtrage, bouclage, tunnels et interfaces « non présentes »
/// (traces conservées par Windows d'anciens périphériques, par exemple des modems USB débranchés).
/// </summary>
public sealed class NetworkSection : IInventorySection
{
    private const uint TypeSoftwareLoopback = 24;
    private const uint TypeTunnel = 131;
    private const uint OperStatusUp = 1;
    private const uint OperStatusDormant = 5;
    private const uint OperStatusNotPresent = 6;

    /// <inheritdoc />
    public string Name => "network";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken)
    {
        var details = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => Guid.TryParse(item.Id, out _))
            .GroupBy(item => Guid.Parse(item.Id))
            .ToDictionary(group => group.Key, group => group.First());

        var items = new List<InventoryItem?>();
        foreach (var row in WindowsNetworkCounterSource.ReadRows())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsInventoried(row.Flags, row.OperStatus, row.Type))
            {
                continue;
            }

            details.TryGetValue(Guid.Parse(row.Id), out var adapter);
            var properties = adapter?.GetIPProperties();
            items.Add(InventoryItem.Create(
                InventoryItemKind.Network,
                row.Alias,
                mac: adapter?.GetPhysicalAddress().ToString(),
                addresses: properties?.UnicastAddresses.Select(address => address.Address.ToString()),
                attributes:
                [
                    new("network.adapter", adapter?.Description),
                    new("network.status", row.OperStatus switch { OperStatusUp => "up", OperStatusDormant => "dormant", _ => "down" }),
                    new("network.virtual", row.Flags.HasFlag(NativeMethods.InterfaceFlags.HardwareInterface) ? "false" : "true"),
                    new("network.gateways", Join(properties?.GatewayAddresses.Select(gateway => gateway.Address.ToString()))),
                    new("network.dnsServers", Join(properties?.DnsAddresses.Select(dns => dns.ToString()))),
                ]));
        }

        return items.OfType<InventoryItem>().ToArray();
    }

    /// <summary>Règle de sélection de l'inventaire, exposée pour les tests.</summary>
    internal static bool IsInventoried(NativeMethods.InterfaceFlags flags, uint operStatus, uint type) =>
        !flags.HasFlag(NativeMethods.InterfaceFlags.FilterInterface)
        && type is not TypeSoftwareLoopback and not TypeTunnel
        && operStatus != OperStatusNotPresent;

    private static string? Join(IEnumerable<string>? values)
    {
        var list = values?.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().ToArray() ?? [];
        return list.Length == 0 ? null : string.Join(", ", list);
    }
}
