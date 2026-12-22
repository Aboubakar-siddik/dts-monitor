using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.Tests;

internal static class Samples
{
    public const string Fingerprint = "02207E383864706DDC5019726E4C562C0F10C5F556DC1624B0680DA78F7DFE84";

    public static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 30, 0, TimeSpan.Zero);

    public static EdgeStatus Status(bool databaseReachable = true) => new(
        new ServerInfo("s-1", "0.5.0", "0.4.0", Now.AddHours(-2), @"C:\ProgramData\PcSentinel\Edge"),
        new NamedItem("o-1", "Mon organisation"),
        new SiteInfo("site-1", "Site principal", "PCS"),
        [new NamedItem("g-1", "Postes")],
        "g-1",
        new AgentEndpointInfo(8443, ["192.168.1.70", "10.0.0.5"], ["https://192.168.1.70:8443/", "https://10.0.0.5:8443/"]),
        new TrustInfo(Fingerprint, Now.AddYears(10), Now.AddYears(1), ["localhost", "desktop-8btdkib", "127.0.0.1", "192.168.1.70"]),
        new DatabaseInfo(databaseReachable, "127.0.0.1", 5432, "pc_sentinel_edge", "edge", 1),
        new InstallationCounts(2, 2, 1, 0));

    public static EnrollmentInvitation Invitation() => new(
        "inv-1", "K7QM-2XPA-9DRT-H4WE", Now.AddMinutes(15), "g-1", "Postes", ["https://192.168.1.70:8443/", "https://10.0.0.5:8443/"], Fingerprint);

    public static InstallationSummary Installation(string id, string number, string name, string state) => new(
        id, "a-" + id, number, name, "PF21NDED", "Postes", state == "revoked" ? "revoked" : "active", state, "0.4.11",
        Now.AddDays(-1), state == "online" ? Now.AddSeconds(-20) : Now.AddHours(-3), Now.AddDays(119), Now.AddHours(-1), Now.AddMinutes(-1));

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
            [new SoftwareItem("software", "7-Zip 24.08", "24.08"), new SoftwareItem("service", "PcSentinelAgent", null)]),
        [
            new MeasurementItem("cpu.usage", "system", "percent", Now.AddMinutes(-1), "valid", 12.5),
            new MeasurementItem("memory.available", "system", "bytes", Now.AddMinutes(-1), "valid", 1_885_663_232),
            new MeasurementItem("temperature", "cpu0", "celsius", Now.AddMinutes(-1), "unsupported", null),
        ]);
}
