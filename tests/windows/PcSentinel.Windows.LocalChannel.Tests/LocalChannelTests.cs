using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace PcSentinel.Windows.LocalChannel.Tests;

/// <summary>Échanges réels par canal nommé sur ce poste.</summary>
[Trait("Category", "Windows")]
public sealed class LocalChannelTests
{
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    private static string UniquePipe() => "PcSentinel.Test." + Guid.NewGuid().ToString("N");

    private static async Task<(Task Server, CancellationTokenSource Stop)> StartAsync(string pipe, LocalRequestHandler handler)
    {
        var stop = new CancellationTokenSource();
        var server = new LocalChannelServer(handler, pipe).RunAsync(stop.Token);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        return (server, stop);
    }

    private static Task<LocalResponse> EchoCaller(LocalRequest request, CallerIdentity caller, CancellationToken cancellationToken) =>
        Task.FromResult(LocalResponse.Success(new EnrollmentReply(request.Type, caller.Name, caller.IsAdministrator ? "admin" : "standard")));

    [Fact]
    public async Task Le_service_identifie_lui_meme_l_utilisateur_Windows_appelant()
    {
        var pipe = UniquePipe();
        var (server, stop) = await StartAsync(pipe, EchoCaller);
        using (stop)
        {
            await using var client = await LocalChannelClient.ConnectAsync(null, TimeSpan.FromSeconds(5), pipe, _cancellation);

            var response = await client.SendAsync("status.get", cancellationToken: _cancellation);
            var reply = response.Payload!.Value.Deserialize(LocalChannelJson.Default.EnrollmentReply)!;

            using var current = WindowsIdentity.GetCurrent();
            var elevated = new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator);
            Assert.True(response.Ok);
            Assert.Equal(current.Name, reply.Message);
            Assert.Equal(elevated ? "admin" : "standard", reply.Code);
            await stop.CancelAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5), _cancellation);
        }
    }

    [Fact]
    public async Task Le_traitement_s_execute_sous_l_identite_du_service_et_non_celle_de_l_appelant()
    {
        var pipe = UniquePipe();
        var (server, stop) = await StartAsync(pipe, (request, caller, token) =>
        {
            using var impersonated = WindowsIdentity.GetCurrent(ifImpersonating: true);
            var probe = Path.Combine(Path.GetTempPath(), "pc-sentinel-probe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return Task.FromResult(LocalResponse.Success(new EnrollmentReply(impersonated is null ? "self" : "impersonating", "ok")));
        });
        using (stop)
        {
            await using var client = await LocalChannelClient.ConnectAsync(null, TimeSpan.FromSeconds(5), pipe, _cancellation);

            for (var request = 0; request < 3; request++)
            {
                var response = await client.SendAsync("status.get", cancellationToken: _cancellation);

                Assert.True(response.Ok, response.Message);
                Assert.Equal("self", response.Payload!.Value.Deserialize(LocalChannelJson.Default.EnrollmentReply)!.Outcome);
            }

            await stop.CancelAsync();
        }
    }

    [Fact]
    public async Task Une_version_inconnue_est_refusee_sans_appeler_le_traitement()
    {
        var pipe = UniquePipe();
        var calls = 0;
        var (server, stop) = await StartAsync(pipe, (request, caller, token) =>
        {
            calls++;
            return EchoCaller(request, caller, token);
        });
        using (stop)
        {
            await using var raw = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await raw.ConnectAsync(5000, _cancellation);
            await MessageFraming.WriteAsync(raw, new LocalRequest(99, "status.get"), LocalChannelJson.Default.LocalRequest, _cancellation);
            var response = await MessageFraming.ReadAsync(raw, LocalChannelJson.Default.LocalResponse, _cancellation);

            Assert.False(response!.Ok);
            Assert.Equal(LocalChannelErrors.UnsupportedVersion, response.Error);
            Assert.Equal(0, calls);
            await stop.CancelAsync();
        }
    }

    [Fact]
    public async Task Une_erreur_du_traitement_est_signalee_et_le_canal_reste_utilisable()
    {
        var pipe = UniquePipe();
        var (server, stop) = await StartAsync(pipe, (request, caller, token) =>
            request.Type == "panne" ? throw new InvalidOperationException("détail interne") : EchoCaller(request, caller, token));
        using (stop)
        {
            await using var client = await LocalChannelClient.ConnectAsync(null, TimeSpan.FromSeconds(5), pipe, _cancellation);

            var failed = await client.SendAsync("panne", cancellationToken: _cancellation);
            var next = await client.SendAsync("status.get", cancellationToken: _cancellation);

            Assert.Equal(LocalChannelErrors.Internal, failed.Error);
            Assert.DoesNotContain("détail interne", failed.Message, StringComparison.Ordinal);
            Assert.True(next.Ok);
            await stop.CancelAsync();
        }
    }

    [Fact]
    public async Task Plusieurs_interfaces_peuvent_interroger_le_service_en_meme_temps()
    {
        var pipe = UniquePipe();
        var (server, stop) = await StartAsync(pipe, EchoCaller);
        using (stop)
        {
            var clients = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => LocalChannelClient.ConnectAsync(null, TimeSpan.FromSeconds(5), pipe, _cancellation)));
            try
            {
                var responses = await Task.WhenAll(clients.Select(client => client.SendAsync("status.get", cancellationToken: _cancellation)));

                Assert.All(responses, response => Assert.True(response.Ok));
            }
            finally
            {
                foreach (var client in clients)
                {
                    await client.DisposeAsync();
                }
            }

            await stop.CancelAsync();
        }
    }

    [Fact]
    public async Task Un_message_trop_volumineux_est_refuse_par_l_emetteur_et_par_le_recepteur()
    {
        var pipe = UniquePipe();
        var (server, stop) = await StartAsync(pipe, EchoCaller);
        using (stop)
        {
            await using var client = await LocalChannelClient.ConnectAsync(null, TimeSpan.FromSeconds(5), pipe, _cancellation);
            var huge = JsonSerializer.SerializeToElement(new ServerCheckRequest(new string('x', LocalChannelProtocol.MaxMessageBytes), "f"), LocalChannelJson.Default.ServerCheckRequest);

            await Assert.ThrowsAsync<LocalChannelException>(() => client.SendAsync("server.check", huge, _cancellation));

            await using var raw = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await raw.ConnectAsync(5000, _cancellation);
            await raw.WriteAsync(BitConverter.GetBytes(LocalChannelProtocol.MaxMessageBytes + 1), _cancellation);
            await raw.FlushAsync(_cancellation);
            var buffer = new byte[4];
            Assert.Equal(0, await raw.ReadAtLeastAsync(buffer, 1, throwOnEndOfStream: false, _cancellation));
            await stop.CancelAsync();
        }
    }

    [Fact]
    public async Task Un_canal_qui_n_appartient_pas_au_service_attendu_est_refuse()
    {
        var pipe = UniquePipe();
        var (server, stop) = await StartAsync(pipe, EchoCaller);
        using (stop)
        {
            var notOwner = await Assert.ThrowsAsync<LocalChannelException>(() => LocalChannelClient.ConnectAsync("EventLog", TimeSpan.FromSeconds(5), pipe, _cancellation));
            var unknown = await Assert.ThrowsAsync<LocalChannelException>(() => LocalChannelClient.ConnectAsync("PcSentinelServiceInexistant", TimeSpan.FromSeconds(5), pipe, _cancellation));

            Assert.Contains("n'appartient pas", notOwner.Message, StringComparison.Ordinal);
            Assert.Contains("n'appartient pas", unknown.Message, StringComparison.Ordinal);
            await stop.CancelAsync();
        }
    }

    [Fact]
    public async Task Un_service_absent_est_signale_clairement()
    {
        var error = await Assert.ThrowsAsync<LocalChannelException>(() => LocalChannelClient.ConnectAsync(null, TimeSpan.FromMilliseconds(300), UniquePipe(), _cancellation));

        Assert.Contains("ne répond pas", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Les_droits_du_canal_excluent_le_reseau_et_la_creation_d_instances_par_les_utilisateurs()
    {
        var rules = LocalChannelServer.CreateSecurity()
            .GetAccessRules(true, false, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()
            .ToArray();

        var network = Assert.Single(rules, rule => rule.IdentityReference.Value == new SecurityIdentifier(WellKnownSidType.NetworkSid, null).Value);
        var users = Assert.Single(rules, rule => rule.IdentityReference.Value == new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null).Value);

        Assert.Equal(AccessControlType.Deny, network.AccessControlType);
        Assert.Equal(AccessControlType.Allow, users.AccessControlType);
        Assert.False(users.PipeAccessRights.HasFlag(PipeAccessRights.CreateNewInstance));
        Assert.False(users.PipeAccessRights.HasFlag(PipeAccessRights.ChangePermissions));
    }
}
