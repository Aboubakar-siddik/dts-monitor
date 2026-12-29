using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Hosting;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Application.Tests;

public sealed class AgentSupervisorTests
{
    private readonly FakeTimeProvider _time = new(Contexts.Moment);
    private readonly MemoryIdentityStore _store = new();
    private readonly IdentityState _identity;
    private readonly RecordingFactory _factory = new();
    private readonly AgentSupervisor _supervisor;

    public AgentSupervisorTests()
    {
        _identity = new IdentityState(_store);
        _supervisor = new AgentSupervisor(_identity, new CollectionPolicyHolder(), _factory, _time);
    }

    private static InstallationRecord Active(Guid id) =>
        new(id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), EdgeAddress.Parse("https://edge.local"),
            TrustFingerprint.Parse(new string('E', 64)), new KeyReference("cle", KeyProtection.Tpm), "CERT",
            Contexts.Moment.AddDays(120), InstallationStatus.Active, Contexts.Moment);

    [Fact]
    public async Task La_session_est_reconstruite_a_l_enrolement_et_a_la_revocation_mais_pas_au_renouvellement()
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = _supervisor.RunAsync(stopping.Token);
        await Eventually.TrueAsync(() => _supervisor.SessionsStarted == 1, "session initiale");

        var installation = Active(Guid.NewGuid());
        _store.Installations.Add(installation);
        _identity.Set(installation);
        await Eventually.TrueAsync(() => _supervisor.SessionsStarted == 2, "session de l'installation active");

        _identity.Set(installation with { Key = new KeyReference("cle-2", KeyProtection.Tpm) });
        await _identity.ReportRevokedAsync(TestContext.Current.CancellationToken);
        await Eventually.TrueAsync(() => _supervisor.SessionsStarted == 3, "session après révocation");

        await stopping.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal([null, InstallationStatus.Active, InstallationStatus.Revoked], _factory.Requested.Select(i => i?.Status));
        Assert.Equal(3, _factory.Disposed);
        Assert.Null(_supervisor.CurrentScheduler);
    }

    [Fact]
    public async Task La_veille_est_annoncee_par_la_session_active_et_le_signe_de_vie_peut_etre_avance()
    {
        var client = new ScriptedEdgeClient();
        var policy = new CollectionPolicyHolder(Domain.Policies.CollectionPolicy.LocalDefault.Evaluate(4, 30, 60, 24).Effective);
        var heartbeat = new HeartbeatJob(client, new MemoryDeliveryOutbox(_time), policy, new MemoryPolicyStore(), _time, "0.4.13", TimeSpan.FromSeconds(30));
        var supervisor = new AgentSupervisor(_identity, policy, new HeartbeatFactory(heartbeat), _time);
        var cancellation = TestContext.Current.CancellationToken;

        Assert.False(await supervisor.AnnouncePowerEventAsync(PowerEventName.Suspend, cancellation));
        Assert.False(supervisor.RequestHeartbeat());

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var run = supervisor.RunAsync(stopping.Token);
        await Eventually.TrueAsync(() => supervisor.CurrentScheduler is not null, "session démarrée");

        Assert.True(await supervisor.AnnouncePowerEventAsync(PowerEventName.Suspend, cancellation));
        var announced = Assert.Single(client.Heartbeats);
        Assert.Equal(PowerEventName.Suspend, announced.PowerEvent);
        Assert.Equal(4, announced.PolicyRevision);
        Assert.True(supervisor.RequestHeartbeat());

        await stopping.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
        Assert.False(await supervisor.AnnouncePowerEventAsync(PowerEventName.Shutdown, cancellation));
    }

    private sealed class HeartbeatFactory(HeartbeatJob heartbeat) : IAgentSessionFactory
    {
        public Task<AgentSession> CreateAsync(InstallationRecord? installation, CancellationToken cancellationToken) =>
            Task.FromResult(new AgentSession([heartbeat], Guid.Empty, [], heartbeat));
    }

    private sealed class RecordingFactory : IAgentSessionFactory
    {
        private int _disposed;

        public List<InstallationRecord?> Requested { get; } = [];

        public int Disposed => Volatile.Read(ref _disposed);

        public Task<AgentSession> CreateAsync(InstallationRecord? installation, CancellationToken cancellationToken)
        {
            Requested.Add(installation);
            return Task.FromResult(new AgentSession([TestJob.Every("identity", 900)], installation?.Id ?? Guid.Empty, [new Counter(this)]));
        }

        private sealed class Counter(RecordingFactory owner) : IDisposable
        {
            public void Dispose() => Interlocked.Increment(ref owner._disposed);
        }
    }
}
