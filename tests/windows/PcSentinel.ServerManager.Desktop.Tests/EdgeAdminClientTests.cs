using System.Net;
using System.Text;
using PcSentinel.Server.Common;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.Tests;

public sealed class EdgeAdminClientTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "pcs-manager-tests", Guid.NewGuid().ToString("N"));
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
            new EdgeDatabaseConfig("127.0.0.1", 5432, "pc_sentinel_edge", "edge", new EdgeDatabaseRole("o", "x"), new EdgeDatabaseRole("a", "y")),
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

        var invitation = await client.CreateInvitationAsync(null, _cancellation);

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
