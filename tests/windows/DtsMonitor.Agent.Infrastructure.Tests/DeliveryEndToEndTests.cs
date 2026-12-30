using System.Collections.Concurrent;
using System.Text.Json;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Domain.Delivery;
using DtsMonitor.Agent.Infrastructure.Transport;

namespace DtsMonitor.Agent.Infrastructure.Tests;

/// <summary>Boîte d'envoi SQLite + travail de livraison + client HTTPS réel + serveur de test qui déduplique.</summary>
[Trait("Category", "Windows")]
[Trait("Category", "Poste")]
public sealed class DeliveryEndToEndTests : IDisposable
{
    private readonly TestPki _pki = TestPki.Create();
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    public void Dispose() => _pki.Dispose();

    [Fact]
    public async Task Un_accuse_perdu_entraine_un_renvoi_identique_que_le_serveur_reconnait_comme_doublon()
    {
        await using var store = await StorageFixture.CreateAsync();
        await using var server = await EdgeTestServer.StartAsync(_pki);
        var stored = new ConcurrentDictionary<Guid, string>();
        var dropNextAcknowledgement = true;
        server.Handler = (context, body) =>
        {
            var results = new List<object>();
            foreach (var batch in JsonDocument.Parse(body).RootElement.GetProperty("batches").EnumerateArray())
            {
                var id = batch.GetProperty("id").GetGuid();
                var duplicate = !stored.TryAdd(id, batch.GetRawText());
                Assert.True(!duplicate || stored[id] == batch.GetRawText(), "Le renvoi doit être identique.");
                results.Add(new { id, status = duplicate ? "duplicate" : "accepted" });
            }

            if (dropNextAcknowledgement)
            {
                dropNextAcknowledgement = false;
                context.Abort();
                return Task.CompletedTask;
            }

            return EdgeTestServer.Json(context, 200, JsonSerializer.Serialize(new { receivedAt = "2026-12-18T08:00:01Z", results }));
        };

        var outbox = store.Outbox();
        using var http = AgentHttpClientFactory.Create(server.Address, new ServerTrustAnchor(ServerTrustAnchor.FingerprintOf(_pki.Authority)), new FixedClientCertificate(_pki.Client), "0.4.7");
        var job = new DeliveryJob(outbox, new EdgeAgentHttpClient(http), new RetryPolicy(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15), () => 0.0), store.Time, TimeSpan.FromMinutes(2));
        await outbox.EnqueueAsync(StorageFixture.Measurements(3), _cancellation);

        var lost = await job.ExecuteAsync(_cancellation);
        var afterLoss = await outbox.GetUsageAsync(_cancellation);
        store.Time.Advance(job.PausedUntil - store.Time.GetUtcNow());
        var resent = await job.ExecuteAsync(_cancellation);

        Assert.Equal("0 lot(s) confirmé(s), 3 à renvoyer, 0 isolé(s).", lost.Summary);
        Assert.Equal(3, afterLoss.PendingCount);
        Assert.Equal("3 lot(s) confirmé(s), 0 à renvoyer, 0 isolé(s).", resent.Summary);
        Assert.Equal(3, stored.Count);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(0, (await outbox.GetUsageAsync(_cancellation)).BatchCount);
        var progress = await outbox.GetProgressAsync(_cancellation);
        Assert.Equal(3, progress!.ContinuousSequence);
        Assert.Equal("clear", progress.State);
    }
}
