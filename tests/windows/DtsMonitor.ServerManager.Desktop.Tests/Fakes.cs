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

    public Task<EnrollmentInvitation> CreateInvitationAsync(string? groupId, CancellationToken cancellationToken) =>
        Failure is not null ? Task.FromException<EnrollmentInvitation>(Failure) : Task.FromResult(Samples.Invitation());

    public Task<IReadOnlyList<InstallationSummary>> GetInstallationsAsync(CancellationToken cancellationToken) =>
        Failure is not null ? Task.FromException<IReadOnlyList<InstallationSummary>>(Failure) : Task.FromResult<IReadOnlyList<InstallationSummary>>([.. Installations]);

    public Task<InstallationDetail> GetInstallationAsync(string installationId, CancellationToken cancellationToken) =>
        Task.FromResult(Samples.Detail(Installations.Single(item => item.InstallationId == installationId)));

    public Task<IReadOnlyList<SeriesPoint>> GetSeriesAsync(string assetId, string metric, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        SeriesRequests.Add((assetId, metric, start, end));
        return SeriesFailure is not null ? Task.FromException<IReadOnlyList<SeriesPoint>>(SeriesFailure) : Task.FromResult(Series(metric, start, end));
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
