using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.Tests;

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

    public List<InstallationSummary> Installations { get; } = [Samples.Installation("i-1", "PCS-PC-0001", "PC-COMPTA-01", "online"), Samples.Installation("i-2", "PCS-PC-0002", "PC-DIRECTION", "offline")];

    public List<(string Id, string Reason)> Revocations { get; } = [];

    public int StatusCalls { get; private set; }

    public List<(string AssetId, string Metric, DateTimeOffset Start, DateTimeOffset End)> SeriesRequests { get; } = [];

    public Exception? SeriesFailure { get; set; }

    public Func<string, DateTimeOffset, DateTimeOffset, IReadOnlyList<SeriesPoint>> Series { get; set; } = Samples.Series;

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
    public string Directory => @"C:\ProgramData\PcSentinel\Edge\logs";

    public IReadOnlyList<string> ReadTail(int lines) =>
    [
        "2026-12-22 10:00:00.000 [hôte] Service PcSentinelEdge démarré.",
        "2026-12-22 10:00:01.250 [serveur] [Nest] LOG [Edge] PC Sentinel Edge 0.5.0 démarré (schéma 1).",
    ];
}
