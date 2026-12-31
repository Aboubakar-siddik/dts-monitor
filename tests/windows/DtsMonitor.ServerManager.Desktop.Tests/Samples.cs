using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.Tests;

internal static class Samples
{
    public const string Fingerprint = "02207E383864706DDC5019726E4C562C0F10C5F556DC1624B0680DA78F7DFE84";

    public static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 30, 0, TimeSpan.Zero);

    public static EdgeStatus Status(bool databaseReachable = true) => new(
        new ServerInfo("s-1", "0.5.0", "0.4.0", Now.AddHours(-2), @"C:\ProgramData\DtsMonitor\Edge"),
        new NamedItem("o-1", "Mon organisation"),
        new SiteInfo("site-1", "Site principal", "DTS"),
        [new NamedItem("g-1", "Postes")],
        "g-1",
        new AgentEndpointInfo(8443, ["192.168.1.70", "10.0.0.5"], ["https://192.168.1.70:8443/", "https://10.0.0.5:8443/"]),
        new TrustInfo(Fingerprint, Now.AddYears(10), Now.AddYears(1), ["localhost", "desktop-8btdkib", "127.0.0.1", "192.168.1.70"]),
        new DatabaseInfo(databaseReachable, "127.0.0.1", 5432, "dts_monitor_edge", "edge", 1),
        new InstallationCounts(2, 2, 1, 0));

    public static EnrollmentInvitation Invitation() => new(
        "inv-1", "K7QM-2XPA-9DRT-H4WE", Now.AddMinutes(15), "g-1", "Postes", ["https://192.168.1.70:8443/", "https://10.0.0.5:8443/"], Fingerprint);

    public static InstallationSummary Installation(string id, string number, string name, string state) => new(
        id, "a-" + id, number, name, "PF21NDED", "Postes", state == "revoked" ? "revoked" : "active", state, "0.4.11",
        Now.AddDays(-1), state == "online" ? Now.AddSeconds(-20) : Now.AddHours(-3), Now.AddDays(119), Now.AddHours(-1), Now.AddMinutes(-1));

    /// <summary>
    /// Série d'exemple : une mesure par minute (≤ 24 h) ou une moyenne par heure (au-delà), deux composants pour l'espace
    /// libre, et une interruption de 20 minutes ou de 3 heures au milieu de la période.
    /// </summary>
    public static IReadOnlyList<SeriesPoint> Series(string metric, DateTimeOffset start, DateTimeOffset end)
    {
        var seconds = end - start <= TimeSpan.FromHours(24) ? 60 : 3600;
        var unit = metric switch
        {
            "cpu.usage" => "percent",
            "network.rx" or "network.tx" => "bytesPerSecond",
            _ => "bytes",
        };
        string[] components = metric == "volume.free" ? ["C:", "D:"] : ["system"];
        var gapStart = start + ((end - start) / 2);
        var gapEnd = gapStart + TimeSpan.FromSeconds(seconds * 20);
        var points = new List<SeriesPoint>();
        foreach (var (component, offset) in components.Select((name, index) => (name, index)))
        {
            for (var at = start.AddSeconds(seconds); at < end; at = at.AddSeconds(seconds))
            {
                if (at >= gapStart && at < gapEnd)
                {
                    continue;
                }

                var phase = (at - start).TotalSeconds / (end - start).TotalSeconds * Math.PI * 4;
                var value = unit == "percent" ? 30 + (20 * Math.Sin(phase)) : (100e9 * (offset + 1)) + (5e9 * Math.Sin(phase));
                points.Add(new SeriesPoint(at, seconds, seconds == 60 ? 1 : 58, seconds == 60 ? 1 : 60, value, unit, component));
            }
        }

        return points;
    }

    public static List<IncidentItem> Incidents() =>
    [
        new("inc-1", "a-i-1", "cpu", "open", "warning", Now.AddMinutes(-12), 1, "cpu.high", 1, "system"),
        new("inc-2", "a-i-2", "contact", "acknowledged", "warning", Now.AddHours(-2), 2, "contact.lost", 1, "agent", Now.AddHours(-1)),
        new("inc-3", "a-i-1", "disk", "resolved", "critical", Now.AddHours(-5), 2, "disk.full", 1, "C:", null, Now.AddHours(-1)),
        new("inc-4", "a-i-2", "memory", "closed", "warning", Now.AddDays(-2), 3, "memory.high", 1, "system", null, Now.AddDays(-2), Now.AddDays(-1)),
    ];

    public static List<LocationItem> Locations() =>
    [
        new("site-1", "Site principal", "site", 1, 2, null, "o-1", "DTS", "Africa/Douala", null, null, null, true),
        new("g-1", "Postes", "group", 1, 2, "site-1", "o-1"),
        new("site-2", "Agence Garoua", "site", 3, 0, null, "o-1", "GAR", "Africa/Douala", 9.3, 13.4, null, false),
        new("g-2", "Comptabilité", "group", 2, 0, "site-2", "o-1"),
    ];

    public static List<RefusalItem> Refusals() =>
    [
        new("r-1", "enrollment", "codeExpired", "192.168.1.44", Now.AddDays(-1), Now.AddMinutes(-5), 3),
        new("r-2", "connection", "certificateRevoked", "192.168.1.51", Now.AddHours(-2), Now.AddMinutes(-1), 1, "DESKTOP-OLD"),
    ];

    public static List<RuleItem> Rules() =>
    [
        new("cpu.high", 1, "measurement", "cpu", "Processeur surchargé", "warning", true, 300, Now.AddDays(-1), "cpu.usage", "percent", "above", 90, 80, 300, 0.6),
        new("disk.low", 1, "measurement", "disk", "Disque presque plein", "warning", true, 900, Now.AddDays(-1), "volume.free", "percent", "below", 10, 15, 900, 0.6),
        new("smart.degraded", 1, "smart", "smart", "Santé SMART dégradée", "warning", true, 60, Now.AddDays(-1)),
        new("contact.lost", 2, "contact", "contact", "Perte de contact", "warning", true, 900, Now.AddDays(-1)),
    ];

    public static InstallationDetail Detail(InstallationSummary summary) => new(
        summary,
        new InventoryInfo(
            Now.AddHours(-1),
            "complete",
            summary.AssetName,
            [
                new ComponentItem("system", "ThinkPad T490", "PF21NDED", "unknown", new Dictionary<string, string> { ["manufacturer"] = "LENOVO" }),
                new ComponentItem("cpu", "Intel(R) Core(TM) i7-8565U CPU @ 1.80GHz", null, "unknown", new Dictionary<string, string> { ["cpu.cores"] = "4", ["manufacturer"] = "GenuineIntel" }),
                new ComponentItem("disk", "TOSHIBA KSG60ZMV256G", "48PS10NBT5WQ", "normal", new Dictionary<string, string> { ["capacityBytes"] = "256052966400" }),
            ],
            [new NetworkInterfaceItem("Wi-Fi", "00-11-22-33-44-55", ["192.168.1.20"], "normal")],
            [new SoftwareItem("software", "7-Zip 24.08", "24.08"), new SoftwareItem("service", "DtsMonitorAgent", null)]),
        [
            new MeasurementItem("cpu.usage", "system", "percent", Now.AddMinutes(-1), "valid", 12.5),
            new MeasurementItem("memory.available", "system", "bytes", Now.AddMinutes(-1), "valid", 1_885_663_232),
            new MeasurementItem("temperature", "cpu0", "celsius", Now.AddMinutes(-1), "unsupported", null),
        ]);
}
