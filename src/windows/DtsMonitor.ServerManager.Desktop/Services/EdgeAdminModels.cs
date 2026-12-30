using System.Text.Json;
using System.Text.Json.Serialization;

namespace DtsMonitor.ServerManager.Desktop.Services;

internal sealed record ServerInfo(string Id, string Version, string ContractVersion, DateTimeOffset StartedAt, string DataDirectory);

internal sealed record NamedItem(string Id, string Name);

internal sealed record SiteInfo(string Id, string Name, string Prefix);

internal sealed record AgentEndpointInfo(int Port, IReadOnlyList<string> Addresses, IReadOnlyList<string> Urls);

internal sealed record TrustInfo(string AuthorityFingerprint, DateTimeOffset AuthorityExpiresAt, DateTimeOffset ServerCertificateExpiresAt, IReadOnlyList<string> ServerNames);

internal sealed record DatabaseInfo(bool Reachable, string Host, int Port, string Name, string Schema, int? SchemaVersion);

internal sealed record InstallationCounts(int Total, int Active, int Online, int Revoked);

/// <summary>Réponse de GET /admin/v1/status.</summary>
internal sealed record EdgeStatus(
    ServerInfo Server,
    NamedItem Organization,
    SiteInfo Site,
    IReadOnlyList<NamedItem> Groups,
    string DefaultGroupId,
    AgentEndpointInfo AgentEndpoint,
    TrustInfo Trust,
    DatabaseInfo Database,
    InstallationCounts Installations);

/// <summary>Code d'enrôlement créé (affiché une seule fois).</summary>
internal sealed record EnrollmentInvitation(
    string InvitationId,
    string OneTimeCode,
    DateTimeOffset ExpiresAt,
    string GroupId,
    string GroupName,
    IReadOnlyList<string> ServerUrls,
    string AuthorityFingerprint);

/// <summary>Poste enrôlé.</summary>
internal sealed record InstallationSummary(
    string InstallationId,
    string AssetId,
    string AssetNumber,
    string AssetName,
    string? SerialNumber,
    string GroupName,
    string Status,
    string State,
    string AgentVersion,
    DateTimeOffset EnrolledAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? CertificateExpiresAt,
    DateTimeOffset? LastInventoryAt,
    DateTimeOffset? LastBatchAt,
    DateTimeOffset? AnnouncedAt = null,
    string Health = "normal",
    int ActiveIncidents = 0);

internal sealed record ComponentItem(string Kind, string? Model, string? Serial, string Health, IReadOnlyDictionary<string, string> Attributes);

internal sealed record NetworkInterfaceItem(string Name, string? Mac, IReadOnlyList<string> Addresses, string Health);

internal sealed record SoftwareItem(string Kind, string Name, string? Version);

internal sealed record InventoryInfo(
    DateTimeOffset ObservedAt,
    string Coverage,
    string? HostName,
    IReadOnlyList<ComponentItem> Components,
    IReadOnlyList<NetworkInterfaceItem> NetworkInterfaces,
    IReadOnlyList<SoftwareItem> Software);

internal sealed record MeasurementItem(string Metric, string Component, string Unit, DateTimeOffset MeasuredAt, string Quality, double? Value);

/// <summary>Fiche d'un poste.</summary>
internal sealed record InstallationDetail(InstallationSummary Installation, InventoryInfo? Inventory, IReadOnlyList<MeasurementItem> LatestMeasurements);

/// <summary>Point d'une série (SeriesPoint du contrat) : sans moyenne quand aucune mesure valide n'a été reçue.</summary>
internal sealed record SeriesPoint(DateTimeOffset Start, int Seconds, int ValidCount, int ExpectedCount, double? Average, string Unit, string Component);

/// <summary>Page de points (SeriesPointPage du contrat).</summary>
internal sealed record SeriesPointPage(IReadOnlyList<SeriesPoint> Items, string? NextCursor);

/// <summary>Incident (Incident du contrat 0.5.0).</summary>
internal sealed record IncidentItem(
    string Id,
    string AssetId,
    string Category,
    string State,
    string Severity,
    DateTimeOffset OpenedAt,
    long Revision,
    string RuleCode,
    long RuleVersion,
    string Component,
    DateTimeOffset? AcknowledgedAt = null,
    DateTimeOffset? ResolvedAt = null,
    DateTimeOffset? ClosedAt = null);

/// <summary>Page d'incidents (IncidentPage).</summary>
internal sealed record IncidentPage(IReadOnlyList<IncidentItem> Items, string? NextCursor);

/// <summary>Transition d'un incident (IncidentTransition).</summary>
internal sealed record IncidentTransitionItem(long Revision, DateTimeOffset At, string State, string Actor, string? Comment);

/// <summary>Incident et historique (IncidentDetail).</summary>
internal sealed record IncidentDetail(IncidentItem Incident, IReadOnlyList<IncidentTransitionItem> Transitions);

/// <summary>Décision sur un incident (Transition).</summary>
internal sealed record IncidentTransitionRequest(string Action, string? Comment);

/// <summary>Règle d'alerte (Rule).</summary>
internal sealed record RuleItem(
    string Code,
    long Version,
    string Kind,
    string Category,
    string Name,
    string Severity,
    bool Enabled,
    int HoldSeconds,
    DateTimeOffset UpdatedAt,
    string? Metric = null,
    string? Unit = null,
    string? Direction = null,
    double? OpenThreshold = null,
    double? RecoveryThreshold = null,
    int? RecoverySeconds = null,
    double? MinimumCoverage = null);

/// <summary>Liste des règles (RuleList).</summary>
internal sealed record RuleList(IReadOnlyList<RuleItem> Items);

/// <summary>Modification d'une règle (RuleUpdate).</summary>
internal sealed record RuleUpdateRequest(
    long ExpectedVersion,
    bool Enabled,
    string Severity,
    int HoldSeconds,
    double? OpenThreshold = null,
    double? RecoveryThreshold = null,
    int? RecoverySeconds = null,
    double? MinimumCoverage = null);

internal sealed record RevocationReceipt(string Id, string Status, DateTimeOffset RecordedAt);

internal sealed record ProblemBody(string? Code, string? Title, string? Detail);

/// <summary>Sérialisation des échanges avec l'API d'administration.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(EdgeStatus))]
[JsonSerializable(typeof(EnrollmentInvitation))]
[JsonSerializable(typeof(IReadOnlyList<InstallationSummary>))]
[JsonSerializable(typeof(InstallationDetail))]
[JsonSerializable(typeof(SeriesPointPage))]
[JsonSerializable(typeof(IncidentPage))]
[JsonSerializable(typeof(IncidentDetail))]
[JsonSerializable(typeof(IncidentItem))]
[JsonSerializable(typeof(IncidentTransitionRequest))]
[JsonSerializable(typeof(RuleList))]
[JsonSerializable(typeof(RuleItem))]
[JsonSerializable(typeof(RuleUpdateRequest))]
[JsonSerializable(typeof(RevocationReceipt))]
[JsonSerializable(typeof(ProblemBody))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class AdminJsonContext : JsonSerializerContext;
