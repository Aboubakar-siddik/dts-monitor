using System.Management;
using DtsMonitor.Agent.Application.Inventory;
using DtsMonitor.Agent.Domain.Inventory;

namespace DtsMonitor.Agent.Infrastructure.Inventory;

/// <summary>
/// Disques physiques (Win32_DiskDrive), complétés si possible par le type de support, le bus et l'état de santé
/// déclarés par le service de stockage de Windows (MSFT_PhysicalDisk). Ce n'est pas une lecture SMART détaillée.
/// </summary>
public sealed class DiskSection : IInventorySection
{
    /// <inheritdoc />
    public string Name => "disk";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken)
    {
        var storage = ReadStorageDetails(cancellationToken);
        return Wmi.Query(@"\\.\root\cimv2", "Win32_DiskDrive", ["Index", "Model", "SerialNumber", "Size", "InterfaceType", "FirmwareRevision"], cancellationToken)
            .Select(disk =>
            {
                storage.TryGetValue(disk.Text("Index") ?? string.Empty, out var details);
                return InventoryItem.Create(
                    InventoryItemKind.Disk,
                    disk.Text("Model"),
                    version: disk.Text("FirmwareRevision"),
                    serial: disk.Text("SerialNumber"),
                    capacityBytes: disk.Integer("Size"),
                    health: details.Health,
                    attributes:
                    [
                        new("disk.mediaType", details.MediaType),
                        new("disk.busType", details.BusType ?? disk.Text("InterfaceType")),
                    ]);
            })
            .OfType<InventoryItem>()
            .ToArray();
    }

    /// <summary>Correspondances documentées de MSFT_PhysicalDisk (type de support, bus, santé).</summary>
    internal static (string? MediaType, string? BusType, InventoryHealth? Health) Describe(long? mediaType, long? busType, long? health) =>
    (
        mediaType switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => null },
        busType switch { 3 => "ATA", 7 => "USB", 8 => "RAID", 10 => "SAS", 11 => "SATA", 12 => "SD", 13 => "MMC", 17 => "NVMe", _ => null },
        health switch { 0 => InventoryHealth.Normal, 1 => InventoryHealth.Degraded, 2 => InventoryHealth.Critical, 5 => InventoryHealth.Unknown, _ => null }
    );

    private static Dictionary<string, (string? MediaType, string? BusType, InventoryHealth? Health)> ReadStorageDetails(CancellationToken cancellationToken)
    {
        var details = new Dictionary<string, (string?, string?, InventoryHealth?)>(StringComparer.Ordinal);
        try
        {
            foreach (var disk in Wmi.Query(@"\\.\root\Microsoft\Windows\Storage", "MSFT_PhysicalDisk", ["DeviceId", "MediaType", "BusType", "HealthStatus"], cancellationToken))
            {
                details[disk.Text("DeviceId") ?? string.Empty] = Describe(disk.Integer("MediaType"), disk.Integer("BusType"), disk.Integer("HealthStatus"));
            }
        }
        catch (ManagementException)
        {
            // Service de stockage indisponible ou accès refusé : les informations de base restent fournies.
        }
        catch (UnauthorizedAccessException)
        {
            // Idem.
        }

        return details;
    }
}

/// <summary>Volumes locaux fixes (capacité, système de fichiers, nom de volume).</summary>
public sealed class VolumeSection : IInventorySection
{
    /// <inheritdoc />
    public string Name => "volume";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken)
    {
        var items = new List<InventoryItem?>();
        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = drive.Name.TrimEnd('\\');
            try
            {
                items.Add(drive.IsReady
                    ? InventoryItem.Create(
                        InventoryItemKind.Volume,
                        name,
                        capacityBytes: drive.TotalSize,
                        attributes: [new("volume.fileSystem", drive.DriveFormat), new("volume.label", drive.VolumeLabel)])
                    : InventoryItem.Create(InventoryItemKind.Volume, name, health: InventoryHealth.Unknown));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                items.Add(InventoryItem.Create(InventoryItemKind.Volume, name, health: InventoryHealth.Unknown));
            }
        }

        return items.OfType<InventoryItem>().ToArray();
    }
}
