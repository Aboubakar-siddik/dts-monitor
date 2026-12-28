using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcSentinel.ServerManager.Desktop.Services;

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
    DateTimeOffset? LastBatchAt);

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

internal sealed record RevocationReceipt(string Id, string Status, DateTimeOffset RecordedAt);

internal sealed record ProblemBody(string? Code, string? Title, string? Detail);

/// <summary>Sérialisation des échanges avec l'API d'administration.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(EdgeStatus))]
[JsonSerializable(typeof(EnrollmentInvitation))]
[JsonSerializable(typeof(IReadOnlyList<InstallationSummary>))]
[JsonSerializable(typeof(InstallationDetail))]
[JsonSerializable(typeof(SeriesPointPage))]
[JsonSerializable(typeof(RevocationReceipt))]
[JsonSerializable(typeof(ProblemBody))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class AdminJsonContext : JsonSerializerContext;
