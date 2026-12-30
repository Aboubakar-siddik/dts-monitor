using System.Globalization;
using System.Text.Json;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Delivery;
using DtsMonitor.Agent.Domain.Observations;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Agent.Infrastructure.Transport;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Infrastructure.Tests;

/// <summary>Client HTTPS réel contre un serveur Kestrel local avec certificat client exigé.</summary>
[Trait("Category", "Windows")]
[Trait("Category", "Poste")]
public sealed class EdgeAgentHttpClientTests : IDisposable
{
    private readonly TestPki _pki = TestPki.Create();
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    public void Dispose() => _pki.Dispose();

    private HttpClient Http(EdgeTestServer server, string? pin = null, bool withClientCertificate = true) =>
        AgentHttpClientFactory.Create(
            server.Address,
            new ServerTrustAnchor(pin ?? ServerTrustAnchor.FingerprintOf(_pki.Authority)),
            new FixedClientCertificate(withClientCertificate ? _pki.Client : null),
            "0.4.7");

    private static LocalBatchDto[] Batches(int count) =>
        Enumerable.Range(1, count)
            .Select(sequence => AgentContractMapper.ToDto(new MeasurementBatch(
                BatchId.New(),
                sequence,
                DateTimeOffset.UtcNow,
                [Observation.Valid(Metric.CpuUsage, "system", new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero), 12)])))
            .ToArray();

    private static string Results(params (Guid Id, string Status)[] results) =>
        JsonSerializer.Serialize(new
        {
            receivedAt = "2026-12-18T08:00:01Z",
            results = results.Select(r => r.Status is "accepted" or "duplicate"
                ? (object)new { id = r.Id, status = r.Status }
                : new { id = r.Id, status = r.Status, code = "TEST_CODE" }),
        });

    [Fact]
    public async Task Les_lots_sont_livres_en_mTLS_avec_un_resultat_par_lot()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        var batches = Batches(3);
        server.Handler = (context, _) => EdgeTestServer.Json(context, 200, Results(
            (batches[0].Id, "accepted"), (batches[1].Id, "duplicate"), (batches[2].Id, "rejected")));
        using var http = Http(server);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(batches, _cancellation);

        Assert.Null(result.Failure);
        Assert.Equal(
            [DeliveryOutcomeKind.Accepted, DeliveryOutcomeKind.Duplicate, DeliveryOutcomeKind.Rejected],
            batches.Select(b => result.Outcomes![new BatchId(b.Id)].Kind));
        var request = Assert.Single(server.Requests);
        Assert.Equal("/edge/v1/agent/batches", request.Path);
        Assert.Equal(_pki.Client.Thumbprint, request.ClientThumbprint);
        Assert.Equal(3, JsonDocument.Parse(request.Body).RootElement.GetProperty("batches").GetArrayLength());
    }

    [Fact]
    public async Task Un_resultat_absent_vaut_sans_resultat_et_est_signale()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        var batches = Batches(2);
        server.Handler = (context, _) => EdgeTestServer.Json(context, 200, Results((batches[0].Id, "accepted")));
        using var http = Http(server);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(batches, _cancellation);

        Assert.Equal(DeliveryOutcomeKind.NoResult, result.Outcomes![new BatchId(batches[1].Id)].Kind);
        Assert.Single(result.Anomalies);
    }

    [Theory]
    [InlineData(429, "120", TransportFailureKind.Throttled, 120)]
    [InlineData(503, "30", TransportFailureKind.Unavailable, 30)]
    [InlineData(503, null, TransportFailureKind.Unavailable, null)]
    [InlineData(401, null, TransportFailureKind.Unauthorized, null)]
    [InlineData(403, null, TransportFailureKind.Forbidden, null)]
    [InlineData(404, null, TransportFailureKind.NotFound, null)]
    [InlineData(413, null, TransportFailureKind.RequestRejected, null)]
    [InlineData(422, null, TransportFailureKind.RequestRejected, null)]
    public async Task Les_erreurs_HTTP_sont_traduites_avec_leur_code_et_leur_delai(int status, string? retryAfter, TransportFailureKind expected, int? expectedSeconds)
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        server.Handler = (context, _) => EdgeTestServer.Problem(context, status, "SERVER_CODE", retryAfter);
        using var http = Http(server);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.Equal(new TransportFailure(expected, status, "SERVER_CODE", expectedSeconds is { } s ? TimeSpan.FromSeconds(s) : null), result.Failure);
    }

    [Fact]
    public async Task Un_Retry_After_date_est_converti_en_delai()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        var date = DateTimeOffset.UtcNow.AddSeconds(90).ToString("R", CultureInfo.InvariantCulture);
        server.Handler = (context, _) => EdgeTestServer.Problem(context, 503, "MAINTENANCE", date);
        using var http = Http(server);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.InRange(result.Failure!.RetryAfter!.Value.TotalSeconds, 60, 91);
    }

    [Fact]
    public async Task Une_connexion_coupee_avant_l_accuse_vaut_accuse_perdu()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        server.Handler = (context, _) =>
        {
            context.Abort();
            return Task.CompletedTask;
        };
        using var http = Http(server);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.Equal(TransportFailureKind.Unreachable, result.Failure!.Kind);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Une_reponse_non_conforme_est_signalee()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        server.Handler = (context, _) => EdgeTestServer.Json(context, 200, "{\"inattendu\":true}");
        using var http = Http(server);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.Equal(TransportFailureKind.InvalidResponse, result.Failure!.Kind);
    }

    [Fact]
    public async Task Un_serveur_trop_lent_produit_un_depassement_de_delai()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        server.Handler = (context, _) => Task.Delay(TimeSpan.FromSeconds(10), context.RequestAborted);
        using var http = Http(server);
        http.Timeout = TimeSpan.FromSeconds(1);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.Equal(TransportFailureKind.Timeout, result.Failure!.Kind);
    }

    [Fact]
    public async Task Un_serveur_d_une_autre_autorite_est_refuse_sans_rien_envoyer()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        using var http = Http(server, pin: ServerTrustAnchor.FingerprintOf(_pki.OtherAuthority));

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.Equal(TransportFailureKind.UntrustedServer, result.Failure!.Kind);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task L_empreinte_du_certificat_serveur_peut_servir_d_ancre()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki, sendAuthorityInChain: false);
        server.Handler = (context, body) => EdgeTestServer.Json(context, 200, """{"receivedAt":"2026-12-18T08:00:01Z","policyRevision":3}""");
        using var http = Http(server, pin: ServerTrustAnchor.FingerprintOf(_pki.Server));

        var contact = await new EdgeAgentHttpClient(http).RecordContactAsync(
            new HeartbeatDto { SentAt = DateTimeOffset.UtcNow, AgentVersion = "0.4.7", PolicyRevision = 3, QueueDepth = 0 },
            _cancellation);

        Assert.Equal(3, contact.Value!.PolicyRevision);
    }

    [Fact]
    public async Task L_empreinte_de_l_autorite_exige_que_le_serveur_presente_sa_chaine()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki, sendAuthorityInChain: false);
        using var http = Http(server);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.Equal(TransportFailureKind.UntrustedServer, result.Failure!.Kind);
    }

    [Fact]
    public async Task Sans_certificat_client_le_serveur_refuse_la_connexion()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        using var http = Http(server, withClientCertificate: false);

        var result = await new EdgeAgentHttpClient(http).SendBatchesAsync(Batches(1), _cancellation);

        Assert.NotNull(result.Failure);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Le_signe_de_vie_la_lecture_et_le_resultat_de_politique_suivent_le_contrat()
    {
        await using var server = await EdgeTestServer.StartAsync(_pki);
        server.Handler = (context, _) => context.Request.Path.Value switch
        {
            "/edge/v1/agent/contact" => EdgeTestServer.Json(context, 200, """{"receivedAt":"2026-12-18T08:00:01Z","policyRevision":4}"""),
            "/edge/v1/agent/policy" => EdgeTestServer.Json(context, 200, """{"revision":4,"heartbeatSeconds":60,"sampleSeconds":120,"inventoryHours":12}"""),
            _ => EdgeTestServer.Json(context, 200, $$"""{"id":"{{Guid.NewGuid()}}","revision":4,"recordedAt":"2026-12-18T08:00:02Z"}"""),
        };
        using var http = Http(server);
        var client = new EdgeAgentHttpClient(http);

        var contact = await client.RecordContactAsync(new HeartbeatDto { SentAt = DateTimeOffset.UtcNow, AgentVersion = "0.4.7", PolicyRevision = 3, QueueDepth = 2 }, _cancellation);
        var policy = await client.ReadPolicyAsync(_cancellation);
        var receipt = await client.RecordPolicyResultAsync(CollectionPolicy.LocalDefault.Evaluate(4, 30, 10, 24), _cancellation);

        Assert.Equal(4, contact.Value!.PolicyRevision);
        Assert.Equal(120, policy.Value!.SampleSeconds);
        Assert.Equal(4, receipt.Value!.Revision);
        var requests = server.Requests.ToArray();
        Assert.Equal(["POST", "GET", "POST"], requests.Select(r => r.Method));
        Assert.Contains("\"queueDepth\":2", requests[0].Body, StringComparison.Ordinal);
        Assert.Equal("""{"revision":4,"status":"rejected","code":"INTERVAL_OUT_OF_BOUNDS"}""", requests[2].Body);
    }

    [Fact]
    public void Une_adresse_non_HTTPS_est_refusee()
    {
        Assert.Throws<ArgumentException>(() => AgentHttpClientFactory.Create(
            new Uri("http://192.168.1.10:8443"),
            new ServerTrustAnchor(ServerTrustAnchor.FingerprintOf(_pki.Authority)),
            new FixedClientCertificate(_pki.Client),
            "0.4.7"));
    }
}
