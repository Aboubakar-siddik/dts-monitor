using System.Net;
using System.Text;
using DtsMonitor.Server.Common;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.Tests;

public sealed class EdgeAdminClientTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dts-manager-tests", Guid.NewGuid().ToString("N"));
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private EdgePaths Configure(bool withToken = true)
    {
        var paths = new EdgePaths(_directory);
        EdgeConfigStore.Save(paths, new EdgeConfig(
            new EdgeDatabaseConfig("127.0.0.1", 5432, "dts_monitor_edge", "edge", new EdgeDatabaseRole("o", "x"), new EdgeDatabaseRole("a", "y")),
            new EdgeAgentEndpoint("0.0.0.0", 8443),
            new EdgeAdminEndpoint(18444)));
        if (withToken)
        {
            File.WriteAllText(paths.AdminTokenFile, "jeton-de-test\n");
        }

        return paths;
    }

    [Fact]
    public async Task Le_client_utilise_le_port_de_la_configuration_et_le_jeton_du_dossier_de_donnees()
    {
        var handler = new StubHandler(HttpStatusCode.Created, """{"invitationId":"i","oneTimeCode":"K7QM-2XPA-9DRT-H4WE","expiresAt":"2026-12-22T10:00:00.000Z","groupId":"g","groupName":"Postes","serverUrls":["https://192.168.1.70:8443/"],"authorityFingerprint":"AB"}""");
        using var client = new EdgeAdminClient(Configure(), handler);

        var invitation = await client.CreateInvitationAsync(null, null, _cancellation);

        Assert.Equal("K7QM-2XPA-9DRT-H4WE", invitation.OneTimeCode);
        Assert.Equal("http://127.0.0.1:18444/admin/v1/invitations", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer jeton-de-test", handler.LastRequest.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task Les_refus_du_serveur_sont_traduits_en_messages_lisibles()
    {
        var problem = new StubHandler(HttpStatusCode.NotFound, """{"type":"x","title":"Installation inconnue","status":404,"code":"INSTALLATION_UNKNOWN","traceId":"t"}""", "application/problem+json");
        using var client = new EdgeAdminClient(Configure(), problem);
        var refused = await Assert.ThrowsAsync<EdgeAdminException>(() => client.RevokeAsync("i", "motif", _cancellation));
        Assert.Equal("INSTALLATION_UNKNOWN", refused.Code);
        Assert.Contains("Installation inconnue", refused.Message, StringComparison.Ordinal);

        using var unauthorized = new EdgeAdminClient(Configure(), new StubHandler(HttpStatusCode.Unauthorized, "{}"));
        Assert.Contains("Jeton", (await Assert.ThrowsAsync<EdgeAdminException>(() => unauthorized.GetStatusAsync(_cancellation))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sans_configuration_sans_jeton_ou_serveur_arrete_le_message_l_explique()
    {
        using var unconfigured = new EdgeAdminClient(new EdgePaths(_directory));
        Assert.Contains("non configuré", (await Assert.ThrowsAsync<EdgeAdminException>(() => unconfigured.GetStatusAsync(_cancellation))).Message, StringComparison.Ordinal);

        using var noToken = new EdgeAdminClient(Configure(withToken: false));
        Assert.Contains("Jeton d'administration absent", (await Assert.ThrowsAsync<EdgeAdminException>(() => noToken.GetStatusAsync(_cancellation))).Message, StringComparison.Ordinal);

        using var stopped = new EdgeAdminClient(Configure());
        Assert.Contains("ne répond pas", (await Assert.ThrowsAsync<EdgeAdminException>(() => stopped.GetStatusAsync(_cancellation))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Les_series_sont_lues_page_apres_page_avec_le_curseur_et_des_dates_UTC()
    {
        var handler = new SequenceHandler(
            """{"items":[{"start":"2026-12-22T08:00:00Z","seconds":3600,"validCount":58,"expectedCount":60,"average":12.5,"unit":"percent","component":"system"}],"nextCursor":"abc+/="}""",
            """{"items":[{"start":"2026-12-22T09:00:00Z","seconds":3600,"validCount":0,"expectedCount":30,"unit":"percent","component":"system"}]}""");
        using var client = new EdgeAdminClient(Configure(), handler);

        var points = await client.GetSeriesAsync(
            "a-1",
            "cpu.usage",
            new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.FromHours(1)),
            new DateTimeOffset(2026, 12, 22, 9, 30, 0, TimeSpan.Zero),
            _cancellation);

        Assert.Equal(2, points.Count);
        Assert.Equal(12.5, points[0].Average);
        Assert.Null(points[1].Average);
        Assert.Equal((0, 30), (points[1].ValidCount, points[1].ExpectedCount));
        Assert.Equal(
            "http://127.0.0.1:18444/admin/v1/assets/a-1/series?metric=cpu.usage&start=2026-12-15T09:30:00Z&end=2026-12-22T09:30:00Z&limit=200",
            handler.Requests[0]);
        Assert.EndsWith("&limit=200&cursor=abc%2B%2F%3D", handler.Requests[1], StringComparison.Ordinal);
    }

    private sealed class SequenceHandler(params string[] bodies) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public List<HttpRequestMessage> Messages { get; } = [];

        public List<string?> Bodies { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            Messages.Add(request);
            Bodies.Add(request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult());
            var body = bodies[Math.Min(Requests.Count - 1, bodies.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task Les_decisions_sur_un_incident_portent_la_revision_dans_If_Match()
    {
        var handler = new SequenceHandler(
            """{"id":"i","assetId":"a","category":"cpu","state":"acknowledged","severity":"warning","openedAt":"2026-12-29T09:00:00Z","revision":4,"ruleCode":"cpu.high","ruleVersion":1,"component":"system","acknowledgedAt":"2026-12-29T09:30:00Z"}""");
        using var client = new EdgeAdminClient(Configure(), handler);

        var incident = await client.ChangeIncidentAsync("i", 3, "acknowledge", "  pris en charge  ", _cancellation);

        Assert.Equal("acknowledged", incident.State);
        Assert.Equal("http://127.0.0.1:18444/admin/v1/incidents/i/transitions", handler.Requests[0]);
        Assert.Equal("\"3\"", string.Join(',', handler.Messages[0].Headers.GetValues("If-Match")));
        Assert.Equal("""{"action":"acknowledge","comment":"pris en charge"}""", handler.Bodies[0]);
    }

    [Fact]
    public async Task Les_incidents_actifs_d_un_poste_et_les_regles_se_lisent_toutes_pages_comprises()
    {
        var handler = new SequenceHandler(
            """{"items":[{"id":"i1","assetId":"a","category":"disk","state":"open","severity":"critical","openedAt":"2026-12-29T09:00:00Z","revision":1,"ruleCode":"disk.full","ruleVersion":1,"component":"C:"}],"nextCursor":"c1"}""",
            """{"items":[]}""",
            """{"items":[{"code":"contact.lost","version":2,"kind":"contact","category":"contact","name":"Perte de contact","severity":"warning","enabled":true,"holdSeconds":900,"updatedAt":"2026-12-29T09:00:00Z"}]}""");
        using var client = new EdgeAdminClient(Configure(), handler);

        var incidents = await client.GetIncidentsAsync(true, "a", _cancellation);
        var rules = await client.GetRulesAsync(_cancellation);

        Assert.Equal("C:", Assert.Single(incidents).Component);
        Assert.Equal("http://127.0.0.1:18444/admin/v1/incidents?limit=200&active=true&assetId=a", handler.Requests[0]);
        Assert.EndsWith("&cursor=c1", handler.Requests[1], StringComparison.Ordinal);
        Assert.Equal(("contact.lost", 2L), (rules[0].Code, rules[0].Version));
        Assert.Null(rules[0].OpenThreshold);
    }

    private sealed class StubHandler(HttpStatusCode status, string body, string mediaType = "application/json") : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });
        }
    }
}
