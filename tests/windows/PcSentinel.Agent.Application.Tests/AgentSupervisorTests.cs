using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Hosting;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Identity;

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
