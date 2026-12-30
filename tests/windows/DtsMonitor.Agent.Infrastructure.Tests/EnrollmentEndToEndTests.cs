using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Infrastructure.Identity;
using DtsMonitor.Agent.Infrastructure.Storage;
using DtsMonitor.Agent.Infrastructure.Transport;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Infrastructure.Tests;

/// <summary>
/// Enrôlement complet sur ce poste : clé dans la puce TPM, base SQLite, HTTPS réel vers un serveur local simulé qui
/// applique le contrat 0.4.0 (code à usage unique, signature de la demande de certificat, défi et preuve de reprise).
/// </summary>
[Trait("Category", "Windows")]
[Trait("Category", "Poste")]
public sealed class EnrollmentEndToEndTests : IDisposable
{
    private readonly TestPki _pki = TestPki.Create();
    private readonly TrackingKeyStore _keys = new();
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _keys.Dispose();
        _pki.Dispose();
    }

    [Fact]
    public async Task Un_serveur_dont_l_empreinte_differe_est_refuse_avant_la_saisie_du_code()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki, clientCertificates: ClientCertificateMode.AllowCertificate);
        await using var agent = await AgentUnderTest.CreateAsync(_keys);
        var otherAuthority = TrustFingerprint.Parse(ServerTrustAnchor.FingerprintOf(_pki.OtherAuthority));

        var check = await agent.Service.CheckServerAsync(EdgeAddress.Parse(server.Address.AbsoluteUri), otherAuthority, _cancellation);
        var attempt = await agent.Service.EnrollAsync(EdgeAddress.Parse(server.Address.AbsoluteUri), otherAuthority, "CODE-1", _cancellation);

        Assert.Equal(EnrollmentResultKind.ServerUntrusted, check.Kind);
        Assert.Equal(EnrollmentResultKind.ServerUntrusted, attempt.Kind);
        Assert.Empty(server.Requests);
        Assert.Empty(_keys.Created);
    }

    [Fact]
    public async Task Une_reponse_perdue_est_reprise_avec_preuve_et_le_poste_utilise_ensuite_sa_cle_TPM_en_mTLS()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki, clientCertificates: ClientCertificateMode.AllowCertificate);
        var edge = new FakeEnrollmentEdge(_pki) { DropNextEnrollmentResponse = true };
        server.Handler = edge.HandleAsync;
        await using var agent = await AgentUnderTest.CreateAsync(_keys);
        var address = EdgeAddress.Parse(server.Address.AbsoluteUri);
        var trust = TrustFingerprint.Parse(ServerTrustAnchor.FingerprintOf(_pki.Authority));

        var lost = await agent.Service.EnrollAsync(address, trust, "CODE-1", _cancellation);
        var resumed = await agent.Service.ResumePendingAsync(_cancellation);

        Assert.Equal(EnrollmentResultKind.Pending, lost.Kind);
        Assert.Equal(EnrollmentResultKind.Enrolled, resumed!.Kind);
        Assert.Equal(1, edge.InstallationsCreated);
        Assert.Equal([true], edge.ProofResults);
        var installation = await new SqliteIdentityStore(agent.Store.Database).GetCurrentAsync(_cancellation);
        Assert.Equal(edge.LastInstallationId, installation!.Id);
        Assert.Equal(KeyProtection.Tpm, installation.Key.Protection);
        Assert.Equal(1, agent.Policy.Current.Revision);

        using var source = new InstallationCertificateSource(agent.Identity);
        using var http = AgentHttpClientFactory.Create(server.Address, new ServerTrustAnchor(trust.Value), source, "0.4.8");
        var contact = await new EdgeAgentHttpClient(http).RecordContactAsync(
            new HeartbeatDto { SentAt = DateTimeOffset.UtcNow, AgentVersion = "0.4.8", PolicyRevision = 1, QueueDepth = 0 },
            _cancellation);

        Assert.NotNull(contact.Value);
        Assert.Equal(source.Current!.Thumbprint, server.Requests.Last().ClientThumbprint);
    }

    [Fact]
    public async Task Le_renouvellement_mTLS_remplace_la_cle_et_une_revocation_est_respectee()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki, clientCertificates: ClientCertificateMode.AllowCertificate);
        var edge = new FakeEnrollmentEdge(_pki);
        server.Handler = edge.HandleAsync;
        await using var agent = await AgentUnderTest.CreateAsync(_keys);
        var address = EdgeAddress.Parse(server.Address.AbsoluteUri);
        var trust = TrustFingerprint.Parse(ServerTrustAnchor.FingerprintOf(_pki.Authority));
        await agent.Service.EnrollAsync(address, trust, "CODE-1", _cancellation);
        var before = agent.Identity.Current!;

        using var source = new InstallationCertificateSource(agent.Identity);
        using var http = AgentHttpClientFactory.Create(server.Address, new ServerTrustAnchor(trust.Value), source, "0.4.8");
        var client = new EdgeAgentHttpClient(http);
        var job = new IdentityJob(agent.Service, agent.Identity, _keys, new SqliteIdentityStore(agent.Store.Database), client, agent.Time);
        agent.Time.Advance(TimeSpan.FromDays(80));

        var renewal = await job.ExecuteAsync(_cancellation);

        var after = agent.Identity.Current!;
        Assert.StartsWith("Certificat renouvelé", renewal.Summary, StringComparison.Ordinal);
        Assert.NotEqual(before.Key, after.Key);
        Assert.False(_keys.Exists(before.Key));
        Assert.Equal(edge.LastClientThumbprint, X509Thumbprint(before.CertificatePem));

        edge.Revoked = true;
        http.DefaultRequestHeaders.ConnectionClose = true;
        var heartbeat = new HeartbeatJob(client, new SqliteBatchOutbox(agent.Store.Database, after.Id, new DpapiContentProtector(), agent.Time), agent.Policy, new SqlitePolicyStore(agent.Store.Database, after.Id, agent.Time), agent.Time, "0.4.8", TimeSpan.FromSeconds(30), agent.Identity);
        var revoked = await heartbeat.ExecuteAsync(_cancellation);

        Assert.Equal("Installation révoquée par le serveur : réenrôlement nécessaire.", revoked.Summary);
        Assert.Equal(InstallationStatus.Revoked, (await new SqliteIdentityStore(agent.Store.Database).GetCurrentAsync(_cancellation))!.Status);
        Assert.Null(source.Current);
    }

    [Fact]
    public async Task Un_code_deja_utilise_est_refuse_et_ne_laisse_ni_cle_ni_installation()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki, clientCertificates: ClientCertificateMode.AllowCertificate);
        var edge = new FakeEnrollmentEdge(_pki);
        server.Handler = edge.HandleAsync;
        await using var agent = await AgentUnderTest.CreateAsync(_keys);
        var trust = TrustFingerprint.Parse(ServerTrustAnchor.FingerprintOf(_pki.Authority));

        var result = await agent.Service.EnrollAsync(EdgeAddress.Parse(server.Address.AbsoluteUri), trust, "CODE-INCONNU", _cancellation);

        Assert.Equal(EnrollmentResultKind.Refused, result.Kind);
        Assert.Equal("INVITATION_INVALID", result.Code);
        Assert.All(_keys.Created, key => Assert.False(_keys.Exists(key)));
        Assert.Null(agent.Identity.Current);
        Assert.Equal(0, edge.InstallationsCreated);
    }

    private static string X509Thumbprint(string pem)
    {
        using var certificate = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(pem);
        return certificate.Thumbprint;
    }

    /// <summary>Agent assemblé comme en production, avec une horloge pilotable.</summary>
    private sealed class AgentUnderTest : IAsyncDisposable
    {
        private AgentUnderTest(StorageFixture store, TrackingKeyStore keys)
        {
            Store = store;
            Time = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var identityStore = new SqliteIdentityStore(store.Database);
            Identity = new IdentityState(identityStore);
            Service = new EnrollmentService(new EdgeEnrollmentHttpClient("0.4.8", Time), keys, identityStore, Identity, Policy, Time);
        }

        public StorageFixture Store { get; }

        public FakeTimeProvider Time { get; }

        public IdentityState Identity { get; }

        public CollectionPolicyHolder Policy { get; } = new();

        public EnrollmentService Service { get; }

        public static async Task<AgentUnderTest> CreateAsync(TrackingKeyStore keys) =>
            new(await StorageFixture.CreateAsync(withInstallation: false), keys);

        public async ValueTask DisposeAsync()
        {
            Service.Dispose();
            await Store.DisposeAsync();
        }
    }

    /// <summary>Serveur local simulé appliquant le contrat 0.4.0 pour l'enrôlement, la reprise, le contact et le renouvellement.</summary>
    private sealed class FakeEnrollmentEdge(TestPki pki)
    {
        private readonly ConcurrentDictionary<Guid, (string Csr, string Response)> _requests = new();
        private readonly ConcurrentDictionary<string, Guid> _challenges = new();
        private readonly HashSet<string> _codes = ["CODE-1"];

        public bool DropNextEnrollmentResponse { get; set; }

        public bool Revoked { get; set; }

        public int InstallationsCreated { get; private set; }

        public Guid LastInstallationId { get; private set; }

        public string? LastClientThumbprint { get; private set; }

        public List<bool> ProofResults { get; } = [];

        public Task HandleAsync(HttpContext context, string body) => context.Request.Path.Value switch
        {
            "/edge/v1/enrollments" => EnrollAsync(context, body),
            "/edge/v1/enrollments/challenges" => ChallengeAsync(context, body),
            "/edge/v1/enrollments/resume" => ResumeAsync(context, body),
            "/edge/v1/agent/contact" => ContactAsync(context),
            "/edge/v1/agent/certificate" => RenewAsync(context, body),
            _ => EdgeTestServer.Problem(context, 404, "NOT_FOUND"),
        };

        private Task EnrollAsync(HttpContext context, string body)
        {
            var request = JsonSerializer.Deserialize(body, AgentJsonContext.Default.EnrollmentRequestDto)!;
            if (!_codes.Remove(request.InvitationCode))
            {
                return EdgeTestServer.Problem(context, 403, "INVITATION_INVALID");
            }

            InstallationsCreated++;
            LastInstallationId = Guid.CreateVersion7();
            var response = JsonSerializer.Serialize(
                new EnrollmentDto
                {
                    RequestId = request.RequestId,
                    InstallationId = LastInstallationId,
                    OrganizationId = Guid.NewGuid(),
                    EdgeId = Guid.NewGuid(),
                    AssetId = Guid.NewGuid(),
                    AssetNumber = "GAR-PC-0001",
                    Certificate = pki.SignRequest(request.CertificateRequest, DateTimeOffset.UtcNow.AddDays(120)),
                    Policy = new CollectionPolicyDto { Revision = 1, HeartbeatSeconds = 30, SampleSeconds = 60, InventoryHours = 24 },
                },
                AgentJsonContext.Default.EnrollmentDto);
            _requests[request.RequestId] = (request.CertificateRequest, response);
            if (DropNextEnrollmentResponse)
            {
                DropNextEnrollmentResponse = false;
                context.Abort();
                return Task.CompletedTask;
            }

            return EdgeTestServer.Json(context, 201, response);
        }

        private Task ChallengeAsync(HttpContext context, string body)
        {
            var request = JsonSerializer.Deserialize(body, AgentJsonContext.Default.ChallengeRequestDto)!;
            if (!_requests.ContainsKey(request.RequestId))
            {
                return EdgeTestServer.Problem(context, 404, "REQUEST_UNKNOWN");
            }

            var challenge = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            _challenges[challenge] = request.RequestId;
            return EdgeTestServer.Json(context, 201, JsonSerializer.Serialize(
                new ChallengeDto { RequestId = request.RequestId, Challenge = challenge, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2) },
                AgentJsonContext.Default.ChallengeDto));
        }

        private Task ResumeAsync(HttpContext context, string body)
        {
            var request = JsonSerializer.Deserialize(body, AgentJsonContext.Default.ResumeRequestDto)!;
            if (!_challenges.TryRemove(request.Challenge, out var owner) || owner != request.RequestId)
            {
                return EdgeTestServer.Problem(context, 422, "CHALLENGE_EXPIRED");
            }

            var (csr, response) = _requests[request.RequestId];
            var publicKey = CertificateRequest.LoadSigningRequestPem(csr, HashAlgorithmName.SHA256).PublicKey.GetECDsaPublicKey()!;
            var signature = Base64Url.DecodeFromChars(request.Proof);
            var verified = new[] { pki.Authority, pki.Server }
                .Select(anchor => Encoding.UTF8.GetBytes(IdentityRules.ResumeProofText(request.RequestId, request.Challenge, TrustFingerprint.Parse(ServerTrustAnchor.FingerprintOf(anchor)))))
                .Any(text => publicKey.VerifyData(text, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            ProofResults.Add(verified);
            return verified ? EdgeTestServer.Json(context, 200, response) : EdgeTestServer.Problem(context, 422, "PROOF_INVALID");
        }

        private Task ContactAsync(HttpContext context)
        {
            if (context.Connection.ClientCertificate is null)
            {
                return EdgeTestServer.Problem(context, 401, "IDENTITY_REQUIRED");
            }

            return Revoked
                ? EdgeTestServer.Problem(context, 401, IdentityState.RevokedCode)
                : EdgeTestServer.Json(context, 200, """{"receivedAt":"2026-12-19T08:00:00Z","policyRevision":1}""");
        }

        private Task RenewAsync(HttpContext context, string body)
        {
            LastClientThumbprint = context.Connection.ClientCertificate?.Thumbprint;
            if (LastClientThumbprint is null)
            {
                return EdgeTestServer.Problem(context, 401, "IDENTITY_REQUIRED");
            }

            var request = JsonSerializer.Deserialize(body, AgentJsonContext.Default.RenewalRequestDto)!;
            return EdgeTestServer.Json(context, 200, JsonSerializer.Serialize(
                new RenewedCertificateDto { Certificate = pki.SignRequest(request.CertificateRequest, DateTimeOffset.UtcNow.AddDays(200)) },
                AgentJsonContext.Default.RenewedCertificateDto));
        }
    }
}
