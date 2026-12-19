using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Delivery;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Domain.Policies;

namespace PcSentinel.Agent.Application.Tests;

public sealed class RevocationTests
{
    private readonly FakeTimeProvider _time = new(Contexts.Moment);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly MemoryIdentityStore _store = new();
    private readonly IdentityState _identity;

    public RevocationTests()
    {
        _identity = new IdentityState(_store);
        var installation = new InstallationRecord(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            EdgeAddress.Parse("https://edge.local"), TrustFingerprint.Parse(new string('C', 64)),
            new KeyReference("cle-1", KeyProtection.Tpm), "CERT", Contexts.Moment.AddDays(120), InstallationStatus.Active, Contexts.Moment);
        _store.Installations.Add(installation);
        _identity.Set(installation);
    }

    [Fact]
    public async Task Une_revocation_recue_a_la_livraison_arrete_l_envoi_et_conserve_les_lots()
    {
        var outbox = new MemoryDeliveryOutbox(_time);
        outbox.Add(3);
        var client = new ScriptedEdgeClient { OnSend = _ => ScriptedEdgeClient.Fail(TransportFailureKind.Unauthorized, 401, IdentityState.RevokedCode) };
        var job = new DeliveryJob(outbox, client, RetryPolicy.CreateDefault(() => 0.5), _time, TimeSpan.FromMinutes(1), _identity);

        var report = await job.ExecuteAsync(_cancellation);

        Assert.Equal(InstallationStatus.Revoked, _identity.Current!.Status);
        Assert.Equal(InstallationStatus.Revoked, Assert.Single(_store.Installations).Status);
        Assert.Equal(3, outbox.Rows.Count);
        Assert.All(outbox.Rows, row => Assert.Equal(DeliveryState.Pending, row.State));
        Assert.Contains(report.Warnings, w => w.StartsWith("Installation révoquée", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Un_401_sans_code_de_revocation_ne_revoque_pas_l_installation()
    {
        var outbox = new MemoryDeliveryOutbox(_time);
        outbox.Add(1);
        var client = new ScriptedEdgeClient { OnSend = _ => ScriptedEdgeClient.Fail(TransportFailureKind.Unauthorized, 401, "CERTIFICATE_EXPIRED") };
        var job = new DeliveryJob(outbox, client, RetryPolicy.CreateDefault(() => 0.5), _time, TimeSpan.FromMinutes(1), _identity);

        await job.ExecuteAsync(_cancellation);

        Assert.True(_identity.IsActive);
    }

    [Fact]
    public async Task Une_revocation_recue_au_signe_de_vie_est_enregistree()
    {
        var policy = new CollectionPolicyHolder(CollectionPolicy.LocalDefault.Evaluate(1, 30, 60, 24).Effective);
        var client = new ScriptedEdgeClient
        {
            OnContact = _ => new(null, new TransportFailure(TransportFailureKind.Unauthorized, 401, IdentityState.RevokedCode)),
        };
        var job = new HeartbeatJob(client, new MemoryDeliveryOutbox(_time), policy, new MemoryPolicyStore(), _time, "0.4.8", TimeSpan.FromSeconds(30), _identity);

        var report = await job.ExecuteAsync(_cancellation);

        Assert.Equal(InstallationStatus.Revoked, _identity.Current!.Status);
        Assert.Equal("Installation révoquée par le serveur : réenrôlement nécessaire.", report.Summary);
    }

    [Fact]
    public async Task La_garde_suspend_les_travaux_sans_installation_active()
    {
        var inner = TestJob.Every("samples", 60);
        var gate = new ActiveInstallationGate(inner, _identity);

        var whileActive = await gate.ExecuteAsync(_cancellation);
        await _identity.ReportRevokedAsync(_cancellation);
        var afterRevocation = await gate.ExecuteAsync(_cancellation);
        var notEnrolled = await new ActiveInstallationGate(inner, new IdentityState(new MemoryIdentityStore())).ExecuteAsync(_cancellation);

        Assert.Equal("ok", whileActive.Summary);
        Assert.Equal("Suspendu : installation révoquée, réenrôlement nécessaire.", afterRevocation.Summary);
        Assert.Equal("Suspendu : agent non enrôlé.", notEnrolled.Summary);
        Assert.Equal(1, inner.Executions);
        Assert.Equal("samples", gate.Name);
    }
}
