using Microsoft.Win32;
using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Domain.Inventory;

namespace PcSentinel.Agent.Infrastructure.Inventory;

/// <summary>
/// Logiciels installés pour la machine (registre, vues 64 et 32 bits). Les composants système, mises à jour et
/// correctifs sont exclus. Les installations propres à un profil utilisateur et certaines applications du
/// Microsoft Store ne sont pas couvertes depuis le compte du service.
/// </summary>
public sealed class SoftwareSection : IInventorySection
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <inheritdoc />
    public string Name => "software";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken)
    {
        var entries = new List<SoftwareEntry>();
        foreach (var (view, architecture) in new[] { (RegistryView.Registry64, "x64"), (RegistryView.Registry32, "x86") })
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var uninstall = baseKey.OpenSubKey(UninstallPath);
            if (uninstall is null)
            {
                continue;
            }

            foreach (var name in uninstall.GetSubKeyNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var key = uninstall.OpenSubKey(name);
                if (key is null)
                {
                    continue;
                }

                entries.Add(new SoftwareEntry(
                    key.GetValue("DisplayName") as string,
                    key.GetValue("DisplayVersion") as string,
                    key.GetValue("Publisher") as string,
                    key.GetValue("SystemComponent") is int systemComponent && systemComponent == 1,
                    key.GetValue("ParentKeyName") as string,
                    key.GetValue("ReleaseType") as string,
                    architecture));
            }
        }

        return Select(entries)
            .Select(entry => InventoryItem.Create(
                InventoryItemKind.Software,
                entry.Name,
                entry.Publisher,
                entry.Version,
                attributes: [new("software.scope", "machine"), new("software.architecture", entry.Architecture)]))
            .OfType<InventoryItem>()
            .ToArray();
    }

    /// <summary>Règles de sélection et de dédoublonnage, exposées pour les tests.</summary>
    internal static IEnumerable<SoftwareEntry> Select(IEnumerable<SoftwareEntry> entries) =>
        entries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Name)
                && !entry.SystemComponent
                && string.IsNullOrWhiteSpace(entry.ParentKeyName)
                && entry.ReleaseType is not ("Update" or "Hotfix" or "Security Update" or "Service Pack"))
            .GroupBy(entry => (entry.Name!.Trim().ToUpperInvariant(), (entry.Version ?? string.Empty).Trim()))
            .Select(group => group.First());

    /// <summary>Entrée brute du registre.</summary>
    internal sealed record SoftwareEntry(
        string? Name,
        string? Version,
        string? Publisher,
        bool SystemComponent,
        string? ParentKeyName,
        string? ReleaseType,
        string Architecture);
}

/// <summary>Nom du poste (nom d'hôte DNS, sans le domaine).</summary>
public sealed class HostNameSource : IHostNameSource
{
    /// <inheritdoc />
    public string? Read() => System.Net.Dns.GetHostName();
}
