using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Agent.Infrastructure.Identity;
using DtsMonitor.Agent.Infrastructure.Storage;
using DtsMonitor.Agent.Infrastructure.Transport;

namespace DtsMonitor.Agent.Service.Tests;

/// <summary>Assemblage réel du service sur ce poste (base temporaire, aucune donnée transmise).</summary>
[Trait("Category", "Windows")]
public sealed class AgentServiceTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dts-monitor-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private AgentDatabase _database = null!;
    private int _schemaVersion;

    public async ValueTask InitializeAsync()
    {
        _database = new AgentDatabase(_directory);
        _schemaVersion = await _database.InitializeAsync(_cancellation);
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
        return ValueTask.CompletedTask;
    }

    private (AgentSessionFactory Factory, IdentityState Identity, CollectionPolicyHolder Policy, SqliteIdentityStore Store, EnrollmentService Enrollment) Compose()
    {
        var store = new SqliteIdentityStore(_database);
        var identity = new IdentityState(store);
        var policy = new CollectionPolicyHolder();
        var keys = new CngMachineKeyStore("DtsMonitorTest-");
        var enrollment = new EnrollmentService(new EdgeEnrollmentHttpClient(AgentOptions.Version, _time), keys, store, identity, policy, _time);
        var factory = new AgentSessionFactory(_database, identity, policy, enrollment, store, keys, new InstallationCertificateSource(identity), _time);
        return (factory, identity, policy, store, enrollment);
    }

    [Fact]
    public async Task Avant_l_enrolement_seul_le_travail_d_identite_est_planifie()
    {
        var (factory, _, _, _, enrollment) = Compose();
        using var _ = enrollment;

        var session = await factory.CreateAsync(null, _cancellation);

        Assert.Equal(["identity"], session.Jobs.Select(job => job.Name));
        Assert.Empty(session.Resources);
    }

    [Fact]
    public async Task Une_installation_active_planifie_tous_les_travaux_avec_sa_politique_enregistree()
    {
        var (factory, _, policy, store, enrollment) = Compose();
        using var _ = enrollment;
        var installation = new InstallationRecord(
            Guid.CreateVersion7(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), EdgeAddress.Parse("https://192.168.1.10:8443"),
            TrustFingerprint.Parse(new string('F', 64)), new KeyReference("DtsMonitorTest-absente", KeyProtection.Tpm), "CERT",
            _time.GetUtcNow().AddDays(120), InstallationStatus.Active, _time.GetUtcNow());
        var request = new PendingEnrollment(Guid.CreateVersion7(), installation.Address, installation.Trust, installation.Key, _time.GetUtcNow());
        await store.SavePendingAsync(request, _cancellation);
        await store.CompleteAsync(request.RequestId, installation, CollectionPolicy.LocalDefault.Evaluate(4, 60, 120, 12).Effective, _cancellation);

        var session = await factory.CreateAsync(installation, _cancellation);

        Assert.Equal(["identity", "measurements", "volumes", "inventory", "delivery", "heartbeat"], session.Jobs.Select(job => job.Name));
        Assert.Equal(4, policy.Current.Revision);
        Assert.Equal(TimeSpan.FromSeconds(120), session.Jobs[1].IntervalFor(policy.Current));
        Assert.Equal(TimeSpan.FromMinutes(5), session.Jobs[2].IntervalFor(policy.Current));
        Assert.Single(session.Resources);
        foreach (var resource in session.Resources)
        {
            resource.Dispose();
        }
    }

    [Fact]
    public async Task L_autodiagnostic_reussit_sous_le_compte_de_test()
    {
        var items = await AgentSelfCheck.RunAsync(_database, _schemaVersion, TimeProvider.System, _cancellation);

        Assert.Equal(["Compte", "Base locale", "Chiffrement DPAPI", "Clé de l'agent", "Mesures", "Inventaire"], items.Select(i => i.Name));
        Assert.All(items, item => Assert.True(item.Succeeded, $"{item.Name} : {item.Detail}"));
    }

    [Fact]
    public void La_version_de_l_agent_respecte_le_contrat()
    {
        Assert.Equal("0.4.14", AgentOptions.Version);
    }
}
