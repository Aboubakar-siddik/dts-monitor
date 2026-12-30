using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Delivery;

namespace DtsMonitor.Agent.Application.Tests;

public sealed class DeliveryJobTests
{
    private static readonly RetryPolicy Retry = new(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15), () => 0.0);

    private readonly FakeTimeProvider _time = new(Contexts.Moment);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly ScriptedEdgeClient _client = new();
    private readonly MemoryDeliveryOutbox _outbox;
    private readonly DeliveryJob _job;

    public DeliveryJobTests()
    {
        _outbox = new MemoryDeliveryOutbox(_time);
        _job = new DeliveryJob(_outbox, _client, Retry, _time, TimeSpan.FromMinutes(2));
    }

    [Fact]
    public async Task Les_lots_sont_envoyes_par_enveloppes_de_50_au_plus_et_retires_apres_confirmation()
    {
        _outbox.Add(120);

        var report = await _job.ExecuteAsync(_cancellation);

        Assert.Equal([50, 50, 20], _client.Envelopes.Select(e => e.Count));
        Assert.Empty(_outbox.Rows);
        Assert.Equal("120 lot(s) confirmé(s), 0 à renvoyer, 0 isolé(s).", report.Summary);
    }

    [Fact]
    public async Task Un_accuse_partiel_ne_retire_que_les_lots_confirmes()
    {
        var ids = _outbox.Add(3);
        _client.OnSend = batches => new BatchSendResult(
            new Dictionary<BatchId, DeliveryOutcome> { [new BatchId(ids[0])] = DeliveryOutcome.Accepted() },
            ["Aucun résultat pour deux lots."],
            null);

        var report = await _job.ExecuteAsync(_cancellation);

        Assert.Single(_client.Envelopes);
        Assert.Equal(ids.Skip(1), _outbox.Rows.Select(r => r.Id));
        Assert.All(_outbox.Rows, row => Assert.Equal(1, row.Attempts));
        Assert.Contains("Aucun résultat pour deux lots.", report.Warnings);
    }

    [Fact]
    public async Task Un_accuse_perdu_conserve_les_lots_suspend_l_envoi_puis_renvoie_les_memes_lots()
    {
        var ids = _outbox.Add(2);
        _client.OnSend = _ => ScriptedEdgeClient.Fail(TransportFailureKind.Unreachable);

        await _job.ExecuteAsync(_cancellation);
        var whilePaused = await _job.ExecuteAsync(_cancellation);
        _time.Advance(_job.PausedUntil - _time.GetUtcNow());
        _client.OnSend = ScriptedEdgeClient.AcceptAll;
        await _job.ExecuteAsync(_cancellation);

        Assert.StartsWith("Envoi suspendu", whilePaused.Summary, StringComparison.Ordinal);
        Assert.Equal(2, _client.Envelopes.Count);
        Assert.Equal(ids, _client.Envelopes[0]);
        Assert.Equal(ids, _client.Envelopes[1]);
        Assert.Empty(_outbox.Rows);
    }

    [Fact]
    public async Task Un_429_respecte_le_Retry_After_du_serveur()
    {
        _outbox.Add(1);
        _client.OnSend = _ => ScriptedEdgeClient.Fail(TransportFailureKind.Throttled, 429, "RATE_LIMITED", TimeSpan.FromSeconds(120));

        await _job.ExecuteAsync(_cancellation);

        var row = Assert.Single(_outbox.Rows);
        Assert.True(row.NextAttemptAt >= _time.GetUtcNow().AddSeconds(120));
        Assert.True(_job.PausedUntil >= _time.GetUtcNow().AddSeconds(120));
        Assert.Equal("RATE_LIMITED", row.LastCode);
        Assert.Equal(DeliveryState.Pending, row.State);
    }

    [Fact]
    public async Task Un_503_sans_delai_suspend_l_envoi_avec_un_delai_croissant()
    {
        _outbox.Add(1);
        _client.OnSend = _ => ScriptedEdgeClient.Fail(TransportFailureKind.Unavailable, 503);

        await _job.ExecuteAsync(_cancellation);
        var firstPause = _job.PausedUntil - _time.GetUtcNow();
        _time.Advance(TimeSpan.FromHours(1));
        await _job.ExecuteAsync(_cancellation);
        var secondPause = _job.PausedUntil - _time.GetUtcNow();

        Assert.True(secondPause > firstPause, "Le délai doit croître après des échecs successifs.");
        Assert.Equal("UNAVAILABLE", Assert.Single(_outbox.Rows).LastCode);
    }

    [Fact]
    public async Task Un_lot_refuse_ou_en_conflit_est_isole_et_jamais_considere_comme_livre()
    {
        var ids = _outbox.Add(3);
        _client.OnSend = batches => new BatchSendResult(
            new Dictionary<BatchId, DeliveryOutcome>
            {
                [new BatchId(ids[0])] = DeliveryOutcome.Accepted(),
                [new BatchId(ids[1])] = DeliveryOutcome.Rejected("SCHEMA_INVALID"),
                [new BatchId(ids[2])] = DeliveryOutcome.Conflict("CONTENT_MISMATCH"),
            },
            [],
            null);

        var report = await _job.ExecuteAsync(_cancellation);

        Assert.Equal("1 lot(s) confirmé(s), 0 à renvoyer, 2 isolé(s).", report.Summary);
        Assert.All(_outbox.Rows, row => Assert.Equal(DeliveryState.Quarantined, row.State));
    }

    [Fact]
    public async Task Une_enveloppe_refusee_en_bloc_est_redecoupee_pour_isoler_le_lot_en_cause()
    {
        var ids = _outbox.Add(4);
        var poisoned = ids[2];
        _client.OnSend = batches => batches.Any(b => b.Id == poisoned)
            ? ScriptedEdgeClient.Fail(TransportFailureKind.RequestRejected, 422, "PAYLOAD_INVALID")
            : ScriptedEdgeClient.AcceptAll(batches);

        var report = await _job.ExecuteAsync(_cancellation);

        var isolated = Assert.Single(_outbox.Rows);
        Assert.Equal(poisoned, isolated.Id);
        Assert.Equal(DeliveryState.Quarantined, isolated.State);
        Assert.Equal("PAYLOAD_INVALID", isolated.LastCode);
        Assert.Equal("3 lot(s) confirmé(s), 0 à renvoyer, 1 isolé(s).", report.Summary);
    }

    [Fact]
    public async Task Une_identite_refusee_suspend_l_envoi_au_moins_15_minutes_sans_isoler_les_lots()
    {
        _outbox.Add(2);
        _client.OnSend = _ => ScriptedEdgeClient.Fail(TransportFailureKind.Unauthorized, 401, "AGENT_REVOKED");

        var report = await _job.ExecuteAsync(_cancellation);

        Assert.True(_job.PausedUntil >= _time.GetUtcNow().AddMinutes(15));
        Assert.All(_outbox.Rows, row => Assert.Equal(DeliveryState.Pending, row.State));
        Assert.Contains(report.Warnings, w => w.Contains("Unauthorized (HTTP 401) AGENT_REVOKED", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Une_file_vide_ne_contacte_pas_le_serveur()
    {
        await _job.ExecuteAsync(_cancellation);

        Assert.Empty(_client.Envelopes);
    }
}
