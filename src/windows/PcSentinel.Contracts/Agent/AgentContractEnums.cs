using System.Text.Json.Serialization;

namespace PcSentinel.Contracts.Agent;

/// <summary>Noms d'indicateurs du contrat.</summary>
public enum MetricName
{
    /// <summary>cpu.usage</summary>
    [JsonStringEnumMemberName("cpu.usage")] CpuUsage,

    /// <summary>memory.used</summary>
    [JsonStringEnumMemberName("memory.used")] MemoryUsed,

    /// <summary>memory.available</summary>
    [JsonStringEnumMemberName("memory.available")] MemoryAvailable,

    /// <summary>volume.free</summary>
    [JsonStringEnumMemberName("volume.free")] VolumeFree,

    /// <summary>network.rx</summary>
    [JsonStringEnumMemberName("network.rx")] NetworkReceived,

    /// <summary>network.tx</summary>
    [JsonStringEnumMemberName("network.tx")] NetworkSent,

    /// <summary>gpu.usage</summary>
    [JsonStringEnumMemberName("gpu.usage")] GpuUsage,

    /// <summary>temperature</summary>
    [JsonStringEnumMemberName("temperature")] Temperature,
}

/// <summary>Événement d'alimentation annoncé dans le dernier signe de vie (contrat 0.5.0, ADR 0014).</summary>
public enum PowerEventName
{
    /// <summary>suspend : mise en veille.</summary>
    [JsonStringEnumMemberName("suspend")] Suspend,

    /// <summary>shutdown : arrêt du poste.</summary>
    [JsonStringEnumMemberName("shutdown")] Shutdown,
}

/// <summary>Unités du contrat.</summary>
public enum UnitName
{
    /// <summary>percent</summary>
    [JsonStringEnumMemberName("percent")] Percent,

    /// <summary>bytes</summary>
    [JsonStringEnumMemberName("bytes")] Bytes,

    /// <summary>bytesPerSecond</summary>
    [JsonStringEnumMemberName("bytesPerSecond")] BytesPerSecond,

    /// <summary>celsius</summary>
    [JsonStringEnumMemberName("celsius")] Celsius,
}

/// <summary>Qualités d'observation du contrat.</summary>
public enum QualityName
{
    /// <summary>valid</summary>
    [JsonStringEnumMemberName("valid")] Valid,

    /// <summary>unsupported</summary>
    [JsonStringEnumMemberName("unsupported")] Unsupported,

    /// <summary>denied</summary>
    [JsonStringEnumMemberName("denied")] Denied,

    /// <summary>error</summary>
    [JsonStringEnumMemberName("error")] Error,

    /// <summary>disabled</summary>
    [JsonStringEnumMemberName("disabled")] Disabled,

    /// <summary>stale</summary>
    [JsonStringEnumMemberName("stale")] Stale,

    /// <summary>warming</summary>
    [JsonStringEnumMemberName("warming")] Warming,
}

/// <summary>Catégories d'éléments d'inventaire.</summary>
public enum InventoryItemKind
{
    /// <summary>system</summary>
    [JsonStringEnumMemberName("system")] System,

    /// <summary>cpu</summary>
    [JsonStringEnumMemberName("cpu")] Cpu,

    /// <summary>memory</summary>
    [JsonStringEnumMemberName("memory")] Memory,

    /// <summary>board</summary>
    [JsonStringEnumMemberName("board")] Board,

    /// <summary>gpu</summary>
    [JsonStringEnumMemberName("gpu")] Gpu,

    /// <summary>disk</summary>
    [JsonStringEnumMemberName("disk")] Disk,

    /// <summary>volume</summary>
    [JsonStringEnumMemberName("volume")] Volume,

    /// <summary>network</summary>
    [JsonStringEnumMemberName("network")] Network,

    /// <summary>software</summary>
    [JsonStringEnumMemberName("software")] Software,

    /// <summary>service</summary>
    [JsonStringEnumMemberName("service")] Service,

    /// <summary>driver</summary>
    [JsonStringEnumMemberName("driver")] Driver,
}

/// <summary>État de santé déclaré d'un élément d'inventaire.</summary>
public enum InventoryHealth
{
    /// <summary>normal</summary>
    [JsonStringEnumMemberName("normal")] Normal,

    /// <summary>degraded</summary>
    [JsonStringEnumMemberName("degraded")] Degraded,

    /// <summary>critical</summary>
    [JsonStringEnumMemberName("critical")] Critical,

    /// <summary>unknown</summary>
    [JsonStringEnumMemberName("unknown")] Unknown,
}

/// <summary>Couverture d'un inventaire.</summary>
public enum InventoryCoverage
{
    /// <summary>partial</summary>
    [JsonStringEnumMemberName("partial")] Partial,

    /// <summary>complete</summary>
    [JsonStringEnumMemberName("complete")] Complete,
}

/// <summary>Résultat par lot renvoyé par le serveur.</summary>
public enum DeliveryStatus
{
    /// <summary>accepted</summary>
    [JsonStringEnumMemberName("accepted")] Accepted,

    /// <summary>duplicate</summary>
    [JsonStringEnumMemberName("duplicate")] Duplicate,

    /// <summary>retry</summary>
    [JsonStringEnumMemberName("retry")] Retry,

    /// <summary>rejected</summary>
    [JsonStringEnumMemberName("rejected")] Rejected,

    /// <summary>conflict</summary>
    [JsonStringEnumMemberName("conflict")] Conflict,
}

/// <summary>Résultat de l'application d'une politique par l'agent.</summary>
public enum PolicyApplicationStatus
{
    /// <summary>applied</summary>
    [JsonStringEnumMemberName("applied")] Applied,

    /// <summary>rejected</summary>
    [JsonStringEnumMemberName("rejected")] Rejected,
}
