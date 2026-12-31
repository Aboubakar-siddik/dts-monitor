using DtsMonitor.ServerManager.Desktop.Printing;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.Tests;

internal sealed class FakeService : IServiceControl
{
    public ServiceState State { get; set; } = ServiceState.Stopped;

    public List<string> Calls { get; } = [];

    public ServiceState GetState() => State;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Calls.Add("start");
        State = ServiceState.Running;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Calls.Add("stop");
        State = ServiceState.Stopped;
        return Task.CompletedTask;
    }
}

internal sealed class FakeAdmin : IEdgeAdminClient
{
    public EdgeStatus? Status { get; set; } = Samples.Status();

    public Exception? Failure { get; set; }

    public List<InstallationSummary> Installations { get; } = [Samples.Installation("i-1", "DTS-PC-0001", "PC-COMPTA-01", "online"), Samples.Installation("i-2", "DTS-PC-0002", "PC-DIRECTION", "offline")];

    public List<(string Id, string Reason)> Revocations { get; } = [];

    public int StatusCalls { get; private set; }

    public List<(string AssetId, string Metric, DateTimeOffset Start, DateTimeOffset End)> SeriesRequests { get; } = [];

    public Exception? SeriesFailure { get; set; }

    public Func<string, DateTimeOffset, DateTimeOffset, IReadOnlyList<SeriesPoint>> Series { get; set; } = Samples.Series;

    public List<IncidentItem> Incidents { get; } = Samples.Incidents();

    public List<RuleItem> Rules { get; } = Samples.Rules();

    public List<(string Id, long Revision, string Action, string? Comment)> Decisions { get; } = [];

    public List<(string Code, RuleUpdateRequest Update)> RuleUpdates { get; } = [];

    public EdgeAdminException? DecisionFailure { get; set; }

    public EdgeAdminException? RuleFailure { get; set; }

    public Task<IReadOnlyList<IncidentItem>> GetIncidentsAsync(bool activeOnly, string? assetId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncidentItem>>(
            [.. Incidents.Where(item => (!activeOnly || item.State != "closed") && (assetId is null || item.AssetId == assetId))]);

    public Task<IncidentDetail> GetIncidentAsync(string incidentId, CancellationToken cancellationToken)
    {
        var incident = Incidents.Single(item => item.Id == incidentId);
        IReadOnlyList<IncidentTransitionItem> transitions =
        [
            new(1, incident.OpenedAt, "open", "server", "Processeur surchargé : au moins 94,5 % sur 5 min (seuil 90 %, 5 mesures)."),
            .. Decisions.Where(item => item.Id == incidentId).Select((item, index) => new IncidentTransitionItem(index + 2, Samples.Now, item.Action == "acknowledge" ? "acknowledged" : "closed", "localAdministrator", item.Comment)),
        ];
        return Task.FromResult(new IncidentDetail(incident, transitions));
    }

    public Task<IncidentItem> ChangeIncidentAsync(string incidentId, long revision, string action, string? comment, CancellationToken cancellationToken)
    {
        if (DecisionFailure is not null)
        {
            return Task.FromException<IncidentItem>(DecisionFailure);
        }

        Decisions.Add((incidentId, revision, action, comment));
        var index = Incidents.FindIndex(item => item.Id == incidentId);
        var state = action switch
        {
            "acknowledge" => "acknowledged",
            "close" => "closed",
            _ => "open",
        };
        Incidents[index] = Incidents[index] with { State = state, Revision = revision + 1 };
        return Task.FromResult(Incidents[index]);
    }

    public Task<IReadOnlyList<RuleItem>> GetRulesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RuleItem>>([.. Rules]);

    public Task<RuleItem> UpdateRuleAsync(string code, RuleUpdateRequest update, CancellationToken cancellationToken)
    {
        if (RuleFailure is not null)
        {
            return Task.FromException<RuleItem>(RuleFailure);
        }

        RuleUpdates.Add((code, update));
        var index = Rules.FindIndex(item => item.Code == code);
        Rules[index] = Rules[index] with
        {
            Version = Rules[index].Version + 1,
            Enabled = update.Enabled,
            Severity = update.Severity,
            HoldSeconds = update.HoldSeconds,
            OpenThreshold = update.OpenThreshold ?? Rules[index].OpenThreshold,
            RecoveryThreshold = update.RecoveryThreshold ?? Rules[index].RecoveryThreshold,
            RecoverySeconds = update.RecoverySeconds ?? Rules[index].RecoverySeconds,
        };
        return Task.FromResult(Rules[index]);
    }

    public Task<EdgeStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        StatusCalls++;
        return Failure is not null ? Task.FromException<EdgeStatus>(Failure) : Task.FromResult(Status!);
    }

    public Task<EnrollmentInvitation> CreateInvitationAsync(string? groupId, string? assetId, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException<EnrollmentInvitation>(Failure);
        }

        InvitationRequests.Add((groupId, assetId));
        return Task.FromResult(Samples.Invitation() with { AssetId = assetId });
    }

    public Task<IReadOnlyList<InstallationSummary>> GetInstallationsAsync(CancellationToken cancellationToken) =>
        Failure is not null ? Task.FromException<IReadOnlyList<InstallationSummary>>(Failure) : Task.FromResult<IReadOnlyList<InstallationSummary>>([.. Installations]);

    public Task<InstallationDetail> GetInstallationAsync(string installationId, CancellationToken cancellationToken) =>
        Task.FromResult(Samples.Detail(Installations.Single(item => item.InstallationId == installationId)));

    public Task<IReadOnlyList<SeriesPoint>> GetSeriesAsync(string assetId, string metric, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        SeriesRequests.Add((assetId, metric, start, end));
        return SeriesFailure is not null ? Task.FromException<IReadOnlyList<SeriesPoint>>(SeriesFailure) : Task.FromResult(Series(metric, start, end));
    }

    // --- Parc (lot 5.5) : modèle en mémoire ------------------------------------------------------------------------

    public string? OrganizationId { get; set; }

    public List<(string? GroupId, string? AssetId)> InvitationRequests { get; } = [];

    public List<OrganizationItem> Organizations { get; } = [new("o-1", "Mon organisation", "active", 2, 1)];

    public List<LocationItem> Locations { get; } = Samples.Locations();

    /// <summary>Postes sans agent enregistrés à la main.</summary>
    public List<AssetItem> ManualAssets { get; } = [];

    /// <summary>État de parc des postes (nom, étiquettes, affectation, cycle de vie, révision).</summary>
    public Dictionary<string, AssetItem> AssetStates { get; } = [];

    public List<AssetQuery> AssetQueries { get; } = [];

    public List<(string Kind, string Id, long Revision, object? Body)> ParcWrites { get; } = [];

    public Dictionary<string, List<AssignmentItem>> Assignments { get; } = [];

    public Dictionary<string, List<AssetEventItem>> Events { get; } = [];

    public Dictionary<string, LabelResolution> LabelIndex { get; } = [];

    public List<RefusalItem> Refusals { get; } = Samples.Refusals();

    public EdgeAdminException? ParcFailure { get; set; }

    private int _labels;

    public Task<IReadOnlyList<OrganizationItem>> GetOrganizationsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OrganizationItem>>([.. Organizations]);

    public Task<OrganizationItem> CreateOrganizationAsync(string name, CancellationToken cancellationToken)
    {
        var created = new OrganizationItem($"o-{Organizations.Count + 1}", name, "active", 0, 1);
        Organizations.Add(created);
        ParcWrites.Add(("createOrganization", created.Id, 0, name));
        return Task.FromResult(created);
    }

    public Task<OrganizationItem> RenameOrganizationAsync(string id, long revision, string name, CancellationToken cancellationToken)
    {
        var index = Organizations.FindIndex(item => item.Id == id);
        Check(Organizations[index].Revision, revision);
        Organizations[index] = Organizations[index] with { Name = name, Revision = revision + 1 };
        ParcWrites.Add(("renameOrganization", id, revision, name));
        return Task.FromResult(Organizations[index]);
    }

    public Task<IReadOnlyList<LocationItem>> GetLocationsAsync(bool includeArchived, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LocationItem>>([.. Locations.Where(item => includeArchived || item.ArchivedAt is null)]);

    public Task<LocationItem> CreateSiteAsync(SiteInput input, CancellationToken cancellationToken)
    {
        if (ParcFailure is not null)
        {
            return Task.FromException<LocationItem>(ParcFailure);
        }

        var site = new LocationItem($"site-{Locations.Count + 1}", input.Name, "site", 1, 0, null, OrganizationId, input.Prefix, input.TimeZone, input.Latitude, input.Longitude, null, false);
        Locations.Add(site);
        ParcWrites.Add(("createSite", site.Id, 0, input));
        return Task.FromResult(site);
    }

    public Task<LocationItem> UpdateSiteAsync(string id, long revision, SiteInput input, CancellationToken cancellationToken)
    {
        var index = Locations.FindIndex(item => item.Id == id);
        Check(Locations[index].Revision, revision);
        if (ParcFailure is not null)
        {
            return Task.FromException<LocationItem>(ParcFailure);
        }

        Locations[index] = Locations[index] with { Name = input.Name, Prefix = input.Prefix, TimeZone = input.TimeZone, Latitude = input.Latitude, Longitude = input.Longitude, Revision = revision + 1 };
        ParcWrites.Add(("updateSite", id, revision, input));
        return Task.FromResult(Locations[index]);
    }

    public Task<LocationItem> CreateGroupAsync(GroupInput input, CancellationToken cancellationToken)
    {
        var group = new LocationItem($"g-{Locations.Count + 1}", input.Name, "group", 1, 0, input.SiteId, OrganizationId);
        Locations.Add(group);
        ParcWrites.Add(("createGroup", group.Id, 0, input));
        return Task.FromResult(group);
    }

    public Task<LocationItem> UpdateGroupAsync(string id, long revision, GroupInput input, CancellationToken cancellationToken)
    {
        var index = Locations.FindIndex(item => item.Id == id);
        Check(Locations[index].Revision, revision);
        Locations[index] = Locations[index] with { Name = input.Name, ParentId = input.SiteId, Revision = revision + 1 };
        ParcWrites.Add(("updateGroup", id, revision, input));
        return Task.FromResult(Locations[index]);
    }

    public Task<long> SetArchivedAsync(string resource, string id, long revision, bool archived, CancellationToken cancellationToken)
    {
        if (ParcFailure is not null)
        {
            return Task.FromException<long>(ParcFailure);
        }

        ParcWrites.Add((archived ? "archive" : "restore", id, revision, resource));
        if (resource == "organizations")
        {
            var index = Organizations.FindIndex(item => item.Id == id);
            Organizations[index] = Organizations[index] with { Status = archived ? "archived" : "active", Revision = revision + 1 };
            return Task.FromResult(revision + 1);
        }

        var location = Locations.FindIndex(item => item.Id == id);
        Locations[location] = Locations[location] with { ArchivedAt = archived ? Samples.Now : null, Revision = revision + 1 };
        return Task.FromResult(revision + 1);
    }

    public Task DeleteAsync(string resource, string id, long revision, CancellationToken cancellationToken)
    {
        if (ParcFailure is not null)
        {
            return Task.FromException(ParcFailure);
        }

        ParcWrites.Add(("delete", id, revision, resource));
        Locations.RemoveAll(item => item.Id == id);
        Organizations.RemoveAll(item => item.Id == id);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AssetItem>> GetAssetsAsync(AssetQuery query, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException<IReadOnlyList<AssetItem>>(Failure);
        }

        AssetQueries.Add(query);
        var items = AllAssets()
            .Where(item => query.IncludeRetired || item.Lifecycle != "retired")
            .Where(item => query.Lifecycle is null || item.Lifecycle == query.Lifecycle)
            .Where(item => query.GroupId is null || item.GroupId == query.GroupId)
            .Where(item => query.SiteId is null || Locations.Any(group => group.Id == item.GroupId && group.ParentId == query.SiteId))
            .Where(item => query.Tag is null || item.Tags.Contains(query.Tag))
            .Where(item => string.IsNullOrWhiteSpace(query.Search)
                || item.AssetNumber.Contains(query.Search.Trim(), StringComparison.OrdinalIgnoreCase)
                || item.Name.Contains(query.Search.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        return Task.FromResult<IReadOnlyList<AssetItem>>(items);
    }

    public Task<AssetItem> GetAssetAsync(string assetId, CancellationToken cancellationToken) =>
        Task.FromResult(AllAssets().Single(item => item.Id == assetId));

    public Task<AssetItem> CreateAssetAsync(AssetInput input, CancellationToken cancellationToken)
    {
        var created = new AssetItem($"m-{ManualAssets.Count + 1}", $"GAR-PC-{ManualAssets.Count + 1:0000}", input.Name, 1, "notEnrolled", "normal", false, input.Lifecycle ?? "inService", [.. input.Tags ?? []], input.GroupId, Serial: input.Serial, Responsible: input.Responsible);
        ManualAssets.Add(created);
        ParcWrites.Add(("createAsset", created.Id, 0, input));
        return Task.FromResult(created);
    }

    public Task<AssetItem> UpdateAssetAsync(string assetId, long revision, AssetUpdate update, CancellationToken cancellationToken)
    {
        var current = Current(assetId, revision);
        ParcWrites.Add(("updateAsset", assetId, revision, update));
        return Task.FromResult(Save(current with { Name = update.Name, Tags = [.. update.Tags.Select(tag => tag.ToLowerInvariant())], Serial = update.Serial ?? current.Serial, Revision = revision + 1 }));
    }

    public Task<AssetItem> ChangeLifecycleAsync(string assetId, long revision, LifecycleChange change, CancellationToken cancellationToken)
    {
        var current = Current(assetId, revision);
        ParcWrites.Add(("lifecycle", assetId, revision, change));
        var until = change.MaintenanceUntil is null ? (DateTimeOffset?)null : DateTimeOffset.Parse(change.MaintenanceUntil, System.Globalization.CultureInfo.InvariantCulture);
        return Task.FromResult(Save(current with { Lifecycle = change.Lifecycle, Maintenance = change.Lifecycle == "maintenance", MaintenanceUntil = until, Revision = revision + 1 }));
    }

    public Task<AssetItem> AssignAsync(string assetId, long revision, AssignmentInput input, CancellationToken cancellationToken)
    {
        var current = Current(assetId, revision);
        ParcWrites.Add(("assign", assetId, revision, input));
        var group = Locations.Single(item => item.Id == input.GroupId);
        var site = Locations.Single(item => item.Id == group.ParentId);
        if (!Assignments.TryGetValue(assetId, out var history))
        {
            Assignments[assetId] = history = [];
        }

        history.Insert(0, new AssignmentItem($"as-{history.Count + 1}", group.Id, group.Name, site.Id, site.Name, Samples.Now, "localAdministrator", input.Reason, null, input.Responsible));
        return Task.FromResult(Save(current with { GroupId = input.GroupId, Responsible = input.Responsible, Revision = revision + 1 }));
    }

    public Task<IReadOnlyList<AssignmentItem>> GetAssignmentsAsync(string assetId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AssignmentItem>>(Assignments.TryGetValue(assetId, out var items) ? [.. items] : []);

    public Task<IReadOnlyList<AssetEventItem>> GetAssetEventsAsync(string assetId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AssetEventItem>>(Events.TryGetValue(assetId, out var items) ? [.. items] : []);

    public Task<LabelItem?> GetLabelAsync(string assetId, CancellationToken cancellationToken)
    {
        var asset = AllAssets().Single(item => item.Id == assetId);
        return Task.FromResult(asset.LabelReference is null ? null : new LabelItem(asset.LabelReference, assetId, Samples.Now, asset.AssetNumber, asset.Name, "Mon organisation"));
    }

    public Task<LabelItem> IssueLabelAsync(string assetId, CancellationToken cancellationToken)
    {
        var asset = AllAssets().Single(item => item.Id == assetId);
        if (asset.LabelReference is { } previous)
        {
            LabelIndex[previous] = LabelIndex[previous] with { Status = "revoked", RevokedAt = Samples.Now };
        }

        var reference = $"DTSM-{++_labels:0000000000000000}";
        LabelIndex[reference] = new LabelResolution(reference, "active", assetId, asset.AssetNumber, "o-1");
        Save(asset with { LabelReference = reference, Revision = asset.Revision + 1 });
        return Task.FromResult(new LabelItem(reference, assetId, Samples.Now, asset.AssetNumber, asset.Name, "Mon organisation"));
    }

    public Task<LabelResolution> LookupLabelAsync(string reference, CancellationToken cancellationToken) =>
        LabelIndex.TryGetValue(reference.Trim().ToUpperInvariant(), out var resolution)
            ? Task.FromResult(resolution)
            : Task.FromException<LabelResolution>(new EdgeAdminException("Étiquette inconnue", "LABEL_UNKNOWN"));

    public Task<IReadOnlyList<string>> GetTagsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([.. AllAssets().SelectMany(item => item.Tags).Distinct().Order(StringComparer.Ordinal)]);

    public Task<IReadOnlyList<RefusalItem>> GetRefusalsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RefusalItem>>([.. Refusals]);

    /// <summary>Postes vus par l'API : installations (agent) puis postes sans agent, avec leur état de parc.</summary>
    private List<AssetItem> AllAssets()
    {
        var fromAgents = Installations.Select(item => new AssetItem(
            item.AssetId,
            item.AssetNumber,
            item.AssetName,
            1,
            item.Status == "revoked" ? "revoked" : item.State,
            item.Health,
            false,
            "inService",
            [],
            "g-1",
            "site-1",
            "o-1",
            item.InstallationId,
            item.AssetName,
            item.SerialNumber,
            LastSeenAt: item.LastSeenAt,
            AnnouncedAt: item.AnnouncedAt,
            ActiveIncidents: item.ActiveIncidents));
        return [.. fromAgents.Concat(ManualAssets).Select(item => AssetStates.TryGetValue(item.Id, out var state)
            ? state with { Agent = item.Agent, LastSeenAt = item.LastSeenAt, AnnouncedAt = item.AnnouncedAt, InstallationId = item.InstallationId }
            : item)];
    }

    private AssetItem Current(string assetId, long revision)
    {
        if (ParcFailure is not null)
        {
            throw ParcFailure;
        }

        var current = AllAssets().Single(item => item.Id == assetId);
        Check(current.Revision, revision);
        return current;
    }

    private AssetItem Save(AssetItem asset)
    {
        AssetStates[asset.Id] = asset;
        return asset;
    }

    private static void Check(long current, long expected)
    {
        if (current != expected)
        {
            throw new EdgeAdminException("Poste modifié entre-temps (HTTP 412).", "PRECONDITION_FAILED");
        }
    }

    public Task<RevocationReceipt> RevokeAsync(string installationId, string reason, CancellationToken cancellationToken)
    {
        Revocations.Add((installationId, reason));
        var index = Installations.FindIndex(item => item.InstallationId == installationId);
        Installations[index] = Installations[index] with { Status = "revoked", State = "revoked" };
        return Task.FromResult(new RevocationReceipt(installationId, "revoked", Samples.Now));
    }
}

internal sealed class FakeProvisioner : IProvisioner
{
    public ProvisionResult Result { get; set; } = new(true, null, null, "18.1", true);

    public List<ProvisionRequest> Requests { get; } = [];

    public Task<ProvisionResult> ProvisionAsync(ProvisionRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(Result);
    }
}

internal sealed class FakeClipboard : IClipboard
{
    public string? Text { get; private set; }

    public void SetText(string text) => Text = text;
}

internal sealed class FakeLogReader : ILogReader
{
    public string Directory => @"C:\ProgramData\DtsMonitor\Edge\logs";

    public IReadOnlyList<string> ReadTail(int lines) =>
    [
        "2026-12-22 10:00:00.000 [hôte] Service DtsMonitorEdge démarré.",
        "2026-12-22 10:00:01.250 [serveur] [Nest] LOG [Edge] DTS Monitor Edge 0.5.0 démarré (schéma 1).",
    ];
}

internal sealed class FakeLabelPrinter : ILabelPrinter
{
    public List<(IReadOnlyList<LabelItem> Labels, LabelLayout Layout, int FirstSlot)> Previews { get; } = [];

    public void Preview(IReadOnlyList<LabelItem> labels, LabelLayout layout, int firstSlot) => Previews.Add((labels, layout, firstSlot));
}
