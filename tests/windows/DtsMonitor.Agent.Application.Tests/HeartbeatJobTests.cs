using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Application.Tests;

public sealed class HeartbeatJobTests
{
    private readonly FakeTimeProvider _time = new(Contexts.Moment);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly ScriptedEdgeClient _client = new();
    private readonly MemoryPolicyStore _store = new();
    private readonly MemoryDeliveryOutbox _outbox;

    public HeartbeatJobTests()
    {
        _outbox = new MemoryDeliveryOutbox(_time);
    }

    private HeartbeatJob Job(CollectionPolicyHolder policy) =>
        new(_client, _outbox, policy, _store, _time, "0.4.7", TimeSpan.FromSeconds(30));

    private static CollectionPolicyHolder Enrolled(long revision = 5) =>
        new(CollectionPolicy.LocalDefault.Evaluate(revision, 30, 60, 24).Effective);

    [Fact]
    public async Task Un_agent_non_enrole_n_envoie_pas_de_signe_de_vie()
    {
        var report = await Job(new CollectionPolicyHolder()).ExecuteAsync(_cancellation);

        Assert.Empty(_client.Heartbeats);
        Assert.Equal("Signe de vie non envoyé : agent non enrôlé.", report.Summary);
    }

    [Fact]
    public async Task L_annonce_de_veille_ou_d_arret_part_immediatement_sans_lecture_de_politique()
    {
        _client.OnContact = heartbeat => new(new ContactDto { ReceivedAt = heartbeat.SentAt, PolicyRevision = 9 }, null);
        var job = Job(Enrolled());

        Assert.True(await job.AnnounceAsync(PowerEventName.Suspend, _cancellation));
        Assert.True(await job.AnnounceAsync(PowerEventName.Shutdown, _cancellation));

        Assert.Equal([PowerEventName.Suspend, PowerEventName.Shutdown], _client.Heartbeats.Select(heartbeat => heartbeat.PowerEvent));
        Assert.Equal(0, _client.PolicyReads);
    }

    [Fact]
    public async Task Aucune_annonce_avant_l_enrolement_ni_si_le_serveur_ne_confirme_pas()
    {
        Assert.False(await Job(new CollectionPolicyHolder()).AnnounceAsync(PowerEventName.Suspend, _cancellation));
        Assert.Empty(_client.Heartbeats);

        _client.OnContact = _ => new(null, new TransportFailure(TransportFailureKind.NotFound, 404));
        Assert.False(await Job(Enrolled()).AnnounceAsync(PowerEventName.Suspend, _cancellation));
        Assert.Single(_client.Heartbeats);
    }

    [Fact]
    public async Task Le_signe_de_vie_ordinaire_n_annonce_aucun_evenement()
    {
        await Job(Enrolled()).ExecuteAsync(_cancellation);

        Assert.Null(Assert.Single(_client.Heartbeats).PowerEvent);
    }

    [Fact]
    public async Task Le_signe_de_vie_annonce_la_revision_et_la_profondeur_de_file()
    {
        _outbox.Add(7);

        var report = await Job(Enrolled()).ExecuteAsync(_cancellation);

        var heartbeat = Assert.Single(_client.Heartbeats);
        Assert.Equal(5, heartbeat.PolicyRevision);
        Assert.Equal(7, heartbeat.QueueDepth);
        Assert.Equal("0.4.7", heartbeat.AgentVersion);
        Assert.Equal(0, _client.PolicyReads);
        Assert.Equal("Signe de vie reçu (file : 7 lot(s)).", report.Summary);
    }

    [Fact]
    public async Task Une_politique_plus_recente_est_lue_appliquee_enregistree_et_confirmee()
    {
        var policy = Enrolled();
        _client.OnContact = heartbeat => new(new ContactDto { ReceivedAt = heartbeat.SentAt, PolicyRevision = 6 }, null);
        _client.OnReadPolicy = () => new(new CollectionPolicyDto { Revision = 6, HeartbeatSeconds = 60, SampleSeconds = 120, InventoryHours = 12 }, null);

        var report = await Job(policy).ExecuteAsync(_cancellation);

        Assert.Equal(6, policy.Current.Revision);
        Assert.Equal(TimeSpan.FromSeconds(120), policy.Current.Sample);
        Assert.Equal(policy.Current, Assert.Single(_store.Saved));
        Assert.True(Assert.Single(_client.PolicyResults).Applied);
        Assert.Equal("Politique 6 appliquée.", report.Summary);
    }

    [Fact]
    public async Task Une_politique_invalide_est_refusee_signalee_et_n_est_pas_relue_a_chaque_signe_de_vie()
    {
        var policy = Enrolled();
        var job = Job(policy);
        _client.OnContact = heartbeat => new(new ContactDto { ReceivedAt = heartbeat.SentAt, PolicyRevision = 6 }, null);
        _client.OnReadPolicy = () => new(new CollectionPolicyDto { Revision = 6, HeartbeatSeconds = 30, SampleSeconds = 10, InventoryHours = 24 }, null);

        var first = await job.ExecuteAsync(_cancellation);
        await job.ExecuteAsync(_cancellation);

        Assert.Equal(5, policy.Current.Revision);
        Assert.Empty(_store.Saved);
        var result = Assert.Single(_client.PolicyResults);
        Assert.Equal(PolicyRejectionCodes.IntervalOutOfBounds, result.RejectionCode);
        Assert.Equal(1, _client.PolicyReads);
        Assert.Equal("Politique 6 refusée (INTERVAL_OUT_OF_BOUNDS) ; politique 5 conservée.", first.Summary);
    }

    [Fact]
    public async Task Un_signe_de_vie_non_recu_est_signale()
    {
        _client.OnContact = _ => new(null, new TransportFailure(TransportFailureKind.Unreachable));

        var report = await Job(Enrolled()).ExecuteAsync(_cancellation);

        Assert.Equal("Signe de vie non reçu par le serveur.", report.Summary);
        Assert.Equal(["Unreachable"], report.Warnings);
    }
}
