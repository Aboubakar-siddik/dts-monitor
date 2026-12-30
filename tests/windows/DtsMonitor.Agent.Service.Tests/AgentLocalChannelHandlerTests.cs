using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Collection;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Application.Hosting;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Domain.Observations;
using DtsMonitor.Agent.Infrastructure.Identity;
using DtsMonitor.Agent.Infrastructure.Storage;
using DtsMonitor.Contracts.Agent;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Service.Tests;

[Trait("Category", "Windows")]
public sealed class AgentLocalChannelHandlerTests : IAsyncLifetime
{
    private static readonly CallerIdentity Standard = new("POSTE\\utilisateur", "S-1-5-21-1", false);
    private static readonly CallerIdentity Administrator = new("POSTE\\admin", "S-1-5-21-2", true);
    private const string Fingerprint = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dts-monitor-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly RecordingEnrollmentClient _server = new();
    private AgentRuntimeHolder _holder = null!;
    private AgentLocalChannelHandler _handler = null!;
    private EnrollmentService? _enrollment;
    private RecentMeasurements _recent = null!;

    public async ValueTask InitializeAsync()
    {
        _holder = new AgentRuntimeHolder(_time);
        _handler = new AgentLocalChannelHandler(_holder, _time);
        var database = new AgentDatabase(_directory);
        await database.InitializeAsync(_cancellation);
        var store = new SqliteIdentityStore(database);
        var identity = new IdentityState(store);
        var policy = new CollectionPolicyHolder();
        _enrollment = new EnrollmentService(_server, new CngMachineKeyStore("DtsMonitorTest-"), store, identity, policy, _time);
        var supervisor = new AgentSupervisor(identity, policy, new NoSessionFactory(), _time);
        _recent = new RecentMeasurements(_time);
        _holder.Runtime = new AgentRuntime(database, store, identity, policy, _enrollment, supervisor, [new SelfCheckItem("Mesures", true, "6 observation(s)")], _recent);
    }

    public ValueTask DisposeAsync()
    {
        _enrollment?.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
        return ValueTask.CompletedTask;
    }

    private Task<LocalResponse> SendAsync(string type, CallerIdentity caller, object? payload = null) =>
        _handler.HandleAsync(new LocalRequest(1, type, payload is null ? null : JsonSerializer.SerializeToElement(payload, payload.GetType(), LocalChannelJson.Default)), caller, _cancellation);

    [Fact]
    public async Task Un_utilisateur_standard_lit_l_etat_du_poste()
    {
        var response = await SendAsync(LocalChannelProtocol.GetStatus, Standard);

        var status = response.Payload!.Value.Deserialize(LocalChannelJson.Default.AgentStatusView)!;
        Assert.True(response.Ok);
        Assert.Equal(Standard, status.Caller);
        Assert.Null(status.Installation);
        Assert.Null(status.StorageProblem);
        Assert.Equal(0, status.Policy.Revision);
        Assert.Equal("Mesures", Assert.Single(status.SelfCheck).Name);
    }

    [Fact]
    public async Task Un_utilisateur_standard_lit_les_mesures_recentes_avec_leur_qualite()
    {
        var now = _time.GetUtcNow();
        _recent.Record(
        [
            Observation.Valid(Metric.CpuUsage, "system", now, 12.5),
            Observation.Unavailable(Metric.Temperature, "cpu0", now, ObservationQuality.Unsupported),
            Observation.Valid(Metric.NetworkReceived, "Wi-Fi", now, 15_000),
        ]);

        var response = await SendAsync(LocalChannelProtocol.GetMeasurements, Standard);

        Assert.True(response.Ok);
        var view = response.Payload!.Value.Deserialize(LocalChannelJson.Default.MeasurementsView)!;
        Assert.Equal(["cpu.usage", "network.rx", "temperature"], view.Series.Select(series => series.Metric));
        var cpu = view.Series[0];
        Assert.Equal(("system", "percent", "valid", 12.5), (cpu.Component, cpu.Unit, cpu.Quality, cpu.Value!.Value));
        Assert.Single(cpu.History);
        var temperature = view.Series[2];
        Assert.Equal(("unsupported", "celsius"), (temperature.Quality, temperature.Unit));
        Assert.Null(temperature.Value);
        Assert.Empty(temperature.History);
    }

    [Fact]
    public async Task Les_mesures_sont_vides_tant_que_le_service_n_est_pas_initialise()
    {
        var handler = new AgentLocalChannelHandler(new AgentRuntimeHolder(_time), _time);

        var response = await handler.HandleAsync(new LocalRequest(1, LocalChannelProtocol.GetMeasurements), Standard, _cancellation);

        Assert.True(response.Ok);
        Assert.Empty(response.Payload!.Value.Deserialize(LocalChannelJson.Default.MeasurementsView)!.Series);
    }

    [Theory]
    [InlineData(LocalChannelProtocol.CheckServer)]
    [InlineData(LocalChannelProtocol.StartEnrollment)]
    [InlineData(LocalChannelProtocol.ResumeEnrollment)]
    public async Task L_enrolement_est_refuse_a_un_utilisateur_standard_meme_si_l_interface_est_contournee(string type)
    {
        var response = await SendAsync(type, Standard, new EnrollmentStartRequest("https://192.168.1.10:8443", Fingerprint, "CODE"));

        Assert.False(response.Ok);
        Assert.Equal(LocalChannelErrors.Forbidden, response.Error);
        Assert.Equal(0, _server.Calls);
    }

    [Theory]
    [InlineData("http://192.168.1.10:8443", Fingerprint, "Adresse du serveur refusée")]
    [InlineData("https://192.168.1.10:8443", "abcd", "Empreinte invalide")]
    public async Task Une_saisie_invalide_est_refusee_avant_tout_contact_avec_le_serveur(string address, string fingerprint, string expected)
    {
        var response = await SendAsync(LocalChannelProtocol.StartEnrollment, Administrator, new EnrollmentStartRequest(address, fingerprint, "CODE"));

        Assert.Equal(LocalChannelErrors.InvalidRequest, response.Error);
        Assert.StartsWith(expected, response.Message, StringComparison.Ordinal);
        Assert.Equal(0, _server.Calls);
    }

    [Fact]
    public async Task Un_administrateur_verifie_le_serveur_par_le_service()
    {
        _server.Failure = new TransportFailure(TransportFailureKind.UntrustedServer);

        var response = await SendAsync(LocalChannelProtocol.CheckServer, Administrator, new ServerCheckRequest("192.168.1.10:8443", Fingerprint.ToUpperInvariant()));

        var reply = response.Payload!.Value.Deserialize(LocalChannelJson.Default.EnrollmentReply)!;
        Assert.Equal("ServerUntrusted", reply.Outcome);
        Assert.Equal(1, _server.Calls);
        Assert.Equal("https://192.168.1.10:8443/", _server.LastAddress);
    }

    [Fact]
    public async Task Sans_demande_en_attente_la_reprise_le_signale()
    {
        var response = await SendAsync(LocalChannelProtocol.ResumeEnrollment, Administrator);

        Assert.Equal("NothingPending", response.Payload!.Value.Deserialize(LocalChannelJson.Default.EnrollmentReply)!.Outcome);
    }

    [Fact]
    public async Task Un_stockage_indisponible_est_presente_a_l_interface()
    {
        var holder = new AgentRuntimeHolder(_time) { StorageProblem = "Stockage local indisponible (Unreadable)." };
        var handler = new AgentLocalChannelHandler(holder, _time);

        var status = (await handler.HandleAsync(new LocalRequest(1, LocalChannelProtocol.GetStatus), Standard, _cancellation)).Payload!.Value.Deserialize(LocalChannelJson.Default.AgentStatusView)!;
        var enrollment = await handler.HandleAsync(new LocalRequest(1, LocalChannelProtocol.ResumeEnrollment), Administrator, _cancellation);

        Assert.Equal("Stockage local indisponible (Unreadable).", status.StorageProblem);
        Assert.Equal(LocalChannelErrors.Unavailable, enrollment.Error);
    }

    [Fact]
    public async Task Une_requete_inconnue_est_refusee()
    {
        Assert.Equal(LocalChannelErrors.UnknownType, (await SendAsync("collecte.supprimer", Administrator)).Error);
    }

    private sealed class NoSessionFactory : IAgentSessionFactory
    {
        public Task<AgentSession> CreateAsync(InstallationRecord? installation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingEnrollmentClient : IEnrollmentClient
    {
        public int Calls { get; private set; }

        public string? LastAddress { get; private set; }

        public TransportFailure? Failure { get; set; }

        public Task<TransportFailure?> VerifyServerAsync(EdgeAddress address, TrustFingerprint trust, CancellationToken cancellationToken)
        {
            Calls++;
            LastAddress = address.ToString();
            return Task.FromResult(Failure);
        }

        public Task<EdgeResponse<EnrollmentDto>> EnrollAsync(EdgeAddress address, TrustFingerprint trust, EnrollmentRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<EdgeResponse<ChallengeDto>> RequestChallengeAsync(EdgeAddress address, TrustFingerprint trust, Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<EdgeResponse<EnrollmentDto>> ResumeAsync(EdgeAddress address, TrustFingerprint trust, ResumeRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
