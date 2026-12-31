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
    string AuthorityFingerprint,
    string? AssetId = null);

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

/// <summary>Organisation (Organization, contrat 0.6.0).</summary>
internal sealed record OrganizationItem(string Id, string Name, string Status, int SiteCount, long Revision, DateTimeOffset? ArchivedAt = null)
{
    /// <summary>Nom affiché dans les listes (« (archivée) » pour une organisation archivée).</summary>
    public string Label => Status == "archived" ? $"{Name} (archivée)" : Name;
}

/// <summary>Liste des organisations (OrganizationPage).</summary>
internal sealed record OrganizationPage(IReadOnlyList<OrganizationItem> Items, string? NextCursor);

/// <summary>Site ou groupe (Location, contrat 0.6.0).</summary>
internal sealed record LocationItem(
    string Id,
    string Name,
    string Kind,
    long Revision,
    int AssetCount = 0,
    string? ParentId = null,
    string? OrganizationId = null,
    string? Prefix = null,
    string? TimeZone = null,
    double? Latitude = null,
    double? Longitude = null,
    DateTimeOffset? ArchivedAt = null,
    bool? NumbersIssued = null);

/// <summary>Sites et groupes (LocationPage).</summary>
internal sealed record LocationPage(IReadOnlyList<LocationItem> Items, string? NextCursor);

/// <summary>Création ou modification d'un site (SiteInput).</summary>
internal sealed record SiteInput(string Name, string Prefix, string TimeZone, double? Latitude = null, double? Longitude = null);

/// <summary>Création ou modification d'un groupe (GroupInput).</summary>
internal sealed record GroupInput(string Name, string SiteId);

/// <summary>Nom d'une organisation (OrganizationInput).</summary>
internal sealed record OrganizationInput(string Name);

/// <summary>Poste (Asset, contrat 0.6.0).</summary>
internal sealed record AssetItem(
    string Id,
    string AssetNumber,
    string Name,
    long Revision,
    string Agent,
    string Health,
    bool Maintenance,
    string Lifecycle,
    IReadOnlyList<string> Tags,
    string? GroupId = null,
    string? SiteId = null,
    string? OrganizationId = null,
    string? InstallationId = null,
    string? Hostname = null,
    string? Serial = null,
    string? Responsible = null,
    DateTimeOffset? LastSeenAt = null,
    DateTimeOffset? MaintenanceUntil = null,
    string? LabelReference = null,
    DateTimeOffset? AnnouncedAt = null,
    int ActiveIncidents = 0);

/// <summary>Page de postes (AssetPage).</summary>
internal sealed record AssetPage(IReadOnlyList<AssetItem> Items, string? NextCursor);

/// <summary>Filtres de la liste des postes.</summary>
internal sealed record AssetQuery(
    string? Search = null,
    string? SiteId = null,
    string? GroupId = null,
    string? Tag = null,
    string? Lifecycle = null,
    bool IncludeRetired = false);

/// <summary>Enregistrement manuel (AssetInput).</summary>
internal sealed record AssetInput(string Name, string GroupId, string? Serial = null, string? Responsible = null, IReadOnlyList<string>? Tags = null, string? Lifecycle = null);

/// <summary>Renommage, série et étiquettes techniques (AssetUpdate).</summary>
internal sealed record AssetUpdate(string Name, IReadOnlyList<string> Tags, string? Serial = null);

/// <summary>Changement de cycle de vie (LifecycleChange).</summary>
/// <remarks>« MaintenanceUntil » est un instant UTC au format du contrat (suffixe « Z »).</remarks>
internal sealed record LifecycleChange(string Lifecycle, string Reason, string? MaintenanceUntil = null);

/// <summary>Affectation à un groupe et à un responsable (AssignmentInput).</summary>
internal sealed record AssignmentInput(string GroupId, string Reason, string? Responsible = null);

/// <summary>Ligne de l'historique des affectations (Assignment).</summary>
internal sealed record AssignmentItem(
    string Id,
    string GroupId,
    string GroupName,
    string SiteId,
    string SiteName,
    DateTimeOffset StartedAt,
    string Actor,
    string Reason,
    DateTimeOffset? EndedAt = null,
    string? Responsible = null);

/// <summary>Historique des affectations (AssignmentPage).</summary>
internal sealed record AssignmentPage(IReadOnlyList<AssignmentItem> Items, string? NextCursor);

/// <summary>Événement de l'historique du poste (AssetEvent).</summary>
internal sealed record AssetEventItem(string Id, DateTimeOffset At, string Kind, string Actor, IReadOnlyDictionary<string, string> Detail, string? Reason = null);

/// <summary>Historique du poste (AssetEventPage).</summary>
internal sealed record AssetEventPage(IReadOnlyList<AssetEventItem> Items, string? NextCursor);

/// <summary>Étiquette QR (QrReference) et textes imprimés.</summary>
internal sealed record LabelItem(string Reference, string AssetId, DateTimeOffset IssuedAt, string? AssetNumber = null, string? AssetName = null, string? OrganizationName = null);

/// <summary>Résolution d'une référence scannée (LabelResolution).</summary>
internal sealed record LabelResolution(string Reference, string Status, string AssetId, string AssetNumber, string? OrganizationId = null, DateTimeOffset? RevokedAt = null);

/// <summary>Référence saisie ou scannée (QrLookup).</summary>
internal sealed record LabelLookup(string Reference);

/// <summary>Étiquettes techniques utilisées (TagList).</summary>
internal sealed record TagList(IReadOnlyList<string> Items);

/// <summary>Tentative refusée (Refusal).</summary>
internal sealed record RefusalItem(string Id, string Kind, string Reason, string Address, DateTimeOffset FirstAt, DateTimeOffset LastAt, long Count, string? Machine = null);

/// <summary>Agents inconnus (RefusalPage).</summary>
internal sealed record RefusalPage(IReadOnlyList<RefusalItem> Items, string? NextCursor);

/// <summary>Demande de code d'enrôlement.</summary>
internal sealed record InvitationRequest(string? GroupId = null, string? AssetId = null);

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
[JsonSerializable(typeof(OrganizationPage))]
[JsonSerializable(typeof(OrganizationItem))]
[JsonSerializable(typeof(OrganizationInput))]
[JsonSerializable(typeof(LocationPage))]
[JsonSerializable(typeof(LocationItem))]
[JsonSerializable(typeof(SiteInput))]
[JsonSerializable(typeof(GroupInput))]
[JsonSerializable(typeof(AssetPage))]
[JsonSerializable(typeof(AssetItem))]
[JsonSerializable(typeof(AssetInput))]
[JsonSerializable(typeof(AssetUpdate))]
[JsonSerializable(typeof(LifecycleChange))]
[JsonSerializable(typeof(AssignmentInput))]
[JsonSerializable(typeof(AssignmentPage))]
[JsonSerializable(typeof(AssetEventPage))]
[JsonSerializable(typeof(LabelItem))]
[JsonSerializable(typeof(LabelResolution))]
[JsonSerializable(typeof(LabelLookup))]
[JsonSerializable(typeof(TagList))]
[JsonSerializable(typeof(RefusalPage))]
[JsonSerializable(typeof(InvitationRequest))]
internal sealed partial class AdminJsonContext : JsonSerializerContext;
