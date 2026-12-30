using Microsoft.Win32;
using DtsMonitor.Agent.Application.Inventory;
using DtsMonitor.Agent.Domain.Inventory;

namespace DtsMonitor.Agent.Infrastructure.Inventory;

/// <summary>Système d'exploitation et poste (fabricant, modèle, numéro de série, mémoire totale, domaine).</summary>
public sealed class SystemSection : IInventorySection
{
    private const string Cimv2 = @"\\.\root\cimv2";

    /// <inheritdoc />
    public string Name => "system";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken)
    {
        var items = new List<InventoryItem?>();
        foreach (var os in Wmi.Query(Cimv2, "Win32_OperatingSystem", ["Caption", "Version", "OSArchitecture", "InstallDate", "Manufacturer"], cancellationToken))
        {
            using var currentVersion = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var revision = currentVersion?.GetValue("UBR") is int ubr ? "." + InventoryValue.Invariant(ubr) : string.Empty;
            items.Add(InventoryItem.Create(
                InventoryItemKind.System,
                os.Text("Caption"),
                manufacturer: os.Text("Manufacturer"),
                version: os.Text("Version") + revision,
                attributes:
                [
                    new("os.displayVersion", currentVersion?.GetValue("DisplayVersion") as string),
                    new("os.architecture", os.Text("OSArchitecture")),
                    new("os.installDate", os.Date("InstallDate")),
                ]));
        }

        var serial = Wmi.Query(Cimv2, "Win32_BIOS", ["SerialNumber"], cancellationToken).Select(row => row.Text("SerialNumber")).FirstOrDefault();
        foreach (var computer in Wmi.Query(Cimv2, "Win32_ComputerSystem", ["Manufacturer", "Model", "TotalPhysicalMemory", "Domain", "PartOfDomain"], cancellationToken))
        {
            var manufacturer = InventoryValue.Clean(computer.Text("Manufacturer"), InventoryItem.MaxFieldLength);
            var model = InventoryValue.Clean(computer.Text("Model"), InventoryItem.MaxFieldLength);
            var joined = computer.TryGetValue("PartOfDomain", out var partOfDomain) && partOfDomain is true;
            items.Add(InventoryItem.Create(
                InventoryItemKind.System,
                model is null ? null : string.Join(' ', new[] { manufacturer, model }.OfType<string>()),
                manufacturer: manufacturer,
                serial: serial,
                capacityBytes: computer.Integer("TotalPhysicalMemory"),
                attributes:
                [
                    new(joined ? "system.domain" : "system.workgroup", computer.Text("Domain")),
                ]));
        }

        return items.OfType<InventoryItem>().ToArray();
    }
}

/// <summary>Carte mère et micrologiciel (BIOS ou UEFI).</summary>
public sealed class BoardSection : IInventorySection
{
    private const string Cimv2 = @"\\.\root\cimv2";

    /// <inheritdoc />
    public string Name => "board";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken)
    {
        var items = new List<InventoryItem?>();
        foreach (var board in Wmi.Query(Cimv2, "Win32_BaseBoard", ["Manufacturer", "Product", "SerialNumber", "Version"], cancellationToken))
        {
            items.Add(InventoryItem.Create(InventoryItemKind.Board, board.Text("Product"), board.Text("Manufacturer"), board.Text("Version"), board.Text("SerialNumber")));
        }

        foreach (var bios in Wmi.Query(Cimv2, "Win32_BIOS", ["Manufacturer", "SMBIOSBIOSVersion", "ReleaseDate"], cancellationToken))
        {
            items.Add(InventoryItem.Create(
                InventoryItemKind.Board,
                "BIOS / UEFI",
                bios.Text("Manufacturer"),
                bios.Text("SMBIOSBIOSVersion"),
                attributes: [new("firmware.releaseDate", bios.Date("ReleaseDate"))]));
        }

        return items.OfType<InventoryItem>().ToArray();
    }
}

/// <summary>Processeurs (modèle, cœurs, processeurs logiques, fréquence maximale).</summary>
public sealed class ProcessorSection : IInventorySection
{
    /// <inheritdoc />
    public string Name => "cpu";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken) =>
        Wmi.Query(@"\\.\root\cimv2", "Win32_Processor", ["Name", "Manufacturer", "NumberOfCores", "NumberOfLogicalProcessors", "MaxClockSpeed"], cancellationToken)
            .Select(cpu => InventoryItem.Create(
                InventoryItemKind.Cpu,
                cpu.Text("Name"),
                cpu.Text("Manufacturer"),
                attributes:
                [
                    new("cpu.cores", cpu.Text("NumberOfCores")),
                    new("cpu.logicalProcessors", cpu.Text("NumberOfLogicalProcessors")),
                    new("cpu.maxClockMHz", cpu.Text("MaxClockSpeed")),
                ]))
            .OfType<InventoryItem>()
            .ToArray();
}

/// <summary>Barrettes de mémoire physique.</summary>
public sealed class MemorySection : IInventorySection
{
    /// <inheritdoc />
    public string Name => "memory";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken) =>
        Wmi.Query(@"\\.\root\cimv2", "Win32_PhysicalMemory", ["DeviceLocator", "Manufacturer", "PartNumber", "SerialNumber", "Capacity", "ConfiguredClockSpeed"], cancellationToken)
            .Select(module => InventoryItem.Create(
                InventoryItemKind.Memory,
                module.Text("DeviceLocator") is { Length: > 0 } locator ? $"Mémoire {locator}" : "Barrette mémoire",
                module.Text("Manufacturer"),
                serial: module.Text("SerialNumber"),
                capacityBytes: module.Integer("Capacity"),
                attributes:
                [
                    new("memory.partNumber", module.Text("PartNumber")),
                    new("memory.speedMHz", module.Text("ConfiguredClockSpeed")),
                ]))
            .OfType<InventoryItem>()
            .ToArray();
}

/// <summary>Cartes graphiques (description, pilote). La mémoire vidéo n'est retenue que si WMI ne la tronque pas.</summary>
public sealed class GraphicsSection : IInventorySection
{
    // Win32_VideoController.AdapterRAM est un entier 32 bits : au-delà d'environ 4 Gio, la valeur est saturée.
    private const long SaturatedAdapterRam = 0xFFF0_0000;

    /// <inheritdoc />
    public string Name => "gpu";

    /// <inheritdoc />
    public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken) =>
        Wmi.Query(@"\\.\root\cimv2", "Win32_VideoController", ["Name", "AdapterCompatibility", "DriverVersion", "AdapterRAM", "VideoProcessor"], cancellationToken)
            .Select(gpu => InventoryItem.Create(
                InventoryItemKind.Gpu,
                gpu.Text("Name"),
                gpu.Text("AdapterCompatibility"),
                gpu.Text("DriverVersion"),
                capacityBytes: gpu.Integer("AdapterRAM") is { } ram && ram < SaturatedAdapterRam ? ram : null,
                attributes: [new("gpu.processor", gpu.Text("VideoProcessor"))]))
            .OfType<InventoryItem>()
            .ToArray();
}
