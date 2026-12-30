using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Application.Hosting;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Agent.Infrastructure.Identity;
using DtsMonitor.Agent.Infrastructure.Storage;
using DtsMonitor.Agent.Infrastructure.Transport;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Service.Tests;

/// <summary>
/// Bout en bout avec le vrai serveur local (Node, PostgreSQL, TLS) et l'assemblage réel de l'agent : enrôlement,
/// reprise après réponse perdue, mesures, inventaire, signe de vie, renouvellement et révocation.
/// Exécuté seulement si DTS_MONITOR_E2E_ADMIN_URL et DTS_MONITOR_E2E_ADMIN_TOKEN désignent un serveur démarré.
/// </summary>
[Trait("Category", "EndToEnd")]
public sealed class EdgeServerEndToEndTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dts-monitor-e2e", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly List<IDisposable> _resources = [];
    private readonly CngMachineKeyStore _keys = new("DtsMonitorE2E-", preferTpm: false);
    private HttpClient? _admin;

    public ValueTask InitializeAsync()
    {
        // L'agent interprète l'heure locale (vérification des certificats) : fuseau réel du poste.
        _time.SetLocalTimeZone(TimeZoneInfo.Local);
        var url = Environment.GetEnvironmentVariable("DTS_MONITOR_E2E_ADMIN_URL");
        var token = Environment.GetEnvironmentVariable("DTS_MONITOR_E2E_ADMIN_TOKEN");
        if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(token))
        {
            _admin = new HttpClient { BaseAddress = new Uri(url) };
            _admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return ValueTask.CompletedTask;
    }

    private HttpClient Admin
    {
        get
        {
            Assert.SkipWhen(_admin is null, "Serveur local de test non désigné (DTS_MONITOR_E2E_ADMIN_URL, DTS_MONITOR_E2E_ADMIN_TOKEN).");
            return _admin!;
        }
    }

    public ValueTask DisposeAsync()
    {
        foreach (var resource in _resources)
        {
            resource.Dispose();
        }

        _admin?.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Le_vrai_agent_s_enrole_transmet_ses_donnees_renouvelle_son_certificat_puis_est_revoque()
    {
        var server = await ReadServerAsync();
        var agent = await ComposeAsync("principal", new EdgeEnrollmentHttpClient(AgentOptions.Version, _time));

        var check = await agent.Enrollment.CheckServerAsync(server.Address, server.Trust, _cancellation);
        Assert.Equal(EnrollmentResultKind.ServerTrusted, check.Kind);
        var wrongTrust = TrustFingerprint.Parse(new string('A', 64));
        Assert.Equal(EnrollmentResultKind.ServerUntrusted, (await agent.Enrollment.CheckServerAsync(server.Address, wrongTrust, _cancellation)).Kind);

        var enrolled = await agent.Enrollment.EnrollAsync(server.Address, server.Trust, await InviteAsync(), _cancellation);
        Assert.True(enrolled.Kind == EnrollmentResultKind.Enrolled, enrolled.Message);
        var installation = enrolled.Installation!;
        Assert.Equal(1, agent.Policy.Current.Revision);

        var session = await agent.Factory.CreateAsync(installation, _cancellation);
        _resources.AddRange(session.Resources);
        var reports = new Dictionary<string, JobRunReport>();
        foreach (var name in new[] { "heartbeat", "measurements", "volumes", "inventory", "delivery" })
        {
            reports[name] = await Job(session, name).ExecuteAsync(_cancellation);
        }

        Assert.Empty(reports["delivery"].Warnings);
        var detail = await ReadInstallationAsync(installation.Id);
        var summary = detail.GetProperty("installation");
        Assert.Equal("online", summary.GetProperty("state").GetString());
        Assert.Equal(AgentOptions.Version, summary.GetProperty("agentVersion").GetString());
        Assert.Equal(Environment.MachineName, summary.GetProperty("assetName").GetString(), ignoreCase: true);
        var inventory = detail.GetProperty("inventory");
        Assert.True(inventory.GetProperty("components").GetArrayLength() > 0, "Aucun composant reçu.");
        Assert.True(inventory.GetProperty("software").GetArrayLength() > 0, "Aucun logiciel reçu.");
        Assert.True(detail.GetProperty("latestMeasurements").GetArrayLength() > 0, "Aucune mesure reçue.");

        // 80 jours plus tard (horloge de l'agent) : renouvellement avec une nouvelle clé, puis échanges avec ce certificat.
        _time.Advance(TimeSpan.FromDays(80));
        var renewal = await Job(session, "identity").ExecuteAsync(_cancellation);
        Assert.StartsWith("Certificat renouvelé", renewal.Summary, StringComparison.Ordinal);
        Assert.NotEqual(installation.Key, agent.Identity.Current!.Key);
        var afterRenewal = await Job(session, "heartbeat").ExecuteAsync(_cancellation);
        Assert.Empty(afterRenewal.Warnings);

        using (var revoke = await Admin.PostAsJsonAsync($"admin/v1/installations/{installation.Id}/revocations", new { reason = "Test de bout en bout" }, _cancellation))
        {
            Assert.True(revoke.IsSuccessStatusCode);
        }

        await Job(session, "heartbeat").ExecuteAsync(_cancellation);
        Assert.Equal(InstallationStatus.Revoked, agent.Identity.Current!.Status);
        _keys.Delete(agent.Identity.Current.Key);
    }

    [Fact]
    public async Task Une_reponse_d_enrolement_perdue_est_reprise_avec_preuve_sans_seconde_installation()
    {
        var server = await ReadServerAsync();
        var agent = await ComposeAsync("reprise", new LosingEnrollmentClient(new EdgeEnrollmentHttpClient(AgentOptions.Version, _time)));

        var lost = await agent.Enrollment.EnrollAsync(server.Address, server.Trust, await InviteAsync(), _cancellation);
        Assert.Equal(EnrollmentResultKind.Pending, lost.Kind);

        var resumed = await agent.Enrollment.ResumePendingAsync(_cancellation);
        Assert.NotNull(resumed);
        Assert.True(resumed.Kind == EnrollmentResultKind.Enrolled, resumed.Message);
        Assert.Contains("après reprise", resumed.Message, StringComparison.Ordinal);

        var installations = await Admin.GetFromJsonAsync<JsonElement>("admin/v1/installations", _cancellation);
        Assert.Single(installations.EnumerateArray(), item => item.GetProperty("installationId").GetGuid() == resumed.Installation!.Id);

        using var revoke = await Admin.PostAsJsonAsync($"admin/v1/installations/{resumed.Installation!.Id}/revocations", new { reason = "Nettoyage du test" }, _cancellation);
        _keys.Delete(resumed.Installation.Key);
    }

    private static IScheduledJob Job(AgentSession session, string name) => session.Jobs.Single(job => job.Name == name);

    private async Task<(EdgeAddress Address, TrustFingerprint Trust)> ReadServerAsync()
    {
        var status = await Admin.GetFromJsonAsync<JsonElement>("admin/v1/status", _cancellation);
        var port = status.GetProperty("agentEndpoint").GetProperty("port").GetInt32();
        var fingerprint = status.GetProperty("trust").GetProperty("authorityFingerprint").GetString()!;
        return (EdgeAddress.Parse($"https://127.0.0.1:{port}"), TrustFingerprint.Parse(fingerprint));
    }

    private async Task<string> InviteAsync()
    {
        using var response = await Admin.PostAsJsonAsync("admin/v1/invitations", new { }, _cancellation);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, _cancellation);
        return body.GetProperty("oneTimeCode").GetString()!;
    }

    private async Task<JsonElement> ReadInstallationAsync(Guid installationId) =>
        await Admin.GetFromJsonAsync<JsonElement>($"admin/v1/installations/{installationId}", _cancellation);

    private async Task<ComposedAgent> ComposeAsync(string name, IEnrollmentClient client)
    {
        var database = new AgentDatabase(Path.Combine(_directory, name));
        await database.InitializeAsync(_cancellation);
        var store = new SqliteIdentityStore(database);
        var identity = new IdentityState(store);
        var policy = new CollectionPolicyHolder();
        var enrollment = new EnrollmentService(client, _keys, store, identity, policy, _time);
        _resources.Add(enrollment);
        var factory = new AgentSessionFactory(database, identity, policy, enrollment, store, _keys, new InstallationCertificateSource(identity), _time);
        return new ComposedAgent(factory, identity, policy, enrollment);
    }

    private sealed record ComposedAgent(AgentSessionFactory Factory, IdentityState Identity, CollectionPolicyHolder Policy, EnrollmentService Enrollment);

    /// <summary>Transmet la demande au serveur mais perd sa réponse (coupure réseau simulée après envoi).</summary>
    private sealed class LosingEnrollmentClient(IEnrollmentClient inner) : IEnrollmentClient
    {
        public Task<TransportFailure?> VerifyServerAsync(EdgeAddress address, TrustFingerprint trust, CancellationToken cancellationToken) =>
            inner.VerifyServerAsync(address, trust, cancellationToken);

        public async Task<EdgeResponse<EnrollmentDto>> EnrollAsync(EdgeAddress address, TrustFingerprint trust, EnrollmentRequestDto request, CancellationToken cancellationToken)
        {
            var delivered = await inner.EnrollAsync(address, trust, request, cancellationToken);
            Assert.NotNull(delivered.Value);
            return new EdgeResponse<EnrollmentDto>(null, new TransportFailure(TransportFailureKind.Timeout));
        }

        public Task<EdgeResponse<ChallengeDto>> RequestChallengeAsync(EdgeAddress address, TrustFingerprint trust, Guid requestId, CancellationToken cancellationToken) =>
            inner.RequestChallengeAsync(address, trust, requestId, cancellationToken);

        public Task<EdgeResponse<EnrollmentDto>> ResumeAsync(EdgeAddress address, TrustFingerprint trust, ResumeRequestDto request, CancellationToken cancellationToken) =>
            inner.ResumeAsync(address, trust, request, cancellationToken);
    }
}
