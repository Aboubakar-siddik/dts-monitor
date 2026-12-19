using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Application.Tests;

public sealed class IdentityJobTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(Contexts.Moment);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly MemoryKeyStore _keys = new();
    private readonly MemoryIdentityStore _store = new();
    private readonly ScriptedEnrollmentClient _enrollmentServer;
    private readonly ScriptedEdgeClient _edge = new();
    private readonly IdentityState _identity;
    private readonly EnrollmentService _service;
    private readonly IdentityJob _job;

    public IdentityJobTests()
    {
        _enrollmentServer = new ScriptedEnrollmentClient(_keys, _time);
        _identity = new IdentityState(_store);
        _service = new EnrollmentService(_enrollmentServer, _keys, _store, _identity, new CollectionPolicyHolder(), _time);
        _job = new IdentityJob(_service, _identity, _keys, _store, _edge, _time);
    }

    public void Dispose()
    {
        _service.Dispose();
        _keys.Dispose();
    }

    private async Task<InstallationRecord> EnrollAsync()
    {
        await _service.EnrollAsync(EdgeAddress.Parse("https://edge.local"), TrustFingerprint.Parse(new string('B', 64)), "CODE-VALIDE", _cancellation);
        return _identity.Current!;
    }

    [Fact]
    public async Task Avant_l_echeance_de_renouvellement_rien_n_est_demande()
    {
        await EnrollAsync();
        _time.Advance(TimeSpan.FromDays(74));

        var report = await _job.ExecuteAsync(_cancellation);

        Assert.Empty(_edge.Renewals);
        Assert.StartsWith("Certificat valide jusqu'au", report.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_certificat_est_renouvele_avec_une_nouvelle_cle_et_l_ancienne_est_supprimee()
    {
        var before = await EnrollAsync();
        _time.Advance(TimeSpan.FromDays(80));
        _edge.OnRenew = request => new(new RenewedCertificateDto { Certificate = MemoryKeyStore.CertificateFor(request.CertificateRequest, _time.GetUtcNow().AddDays(120)) }, null);

        var report = await _job.ExecuteAsync(_cancellation);

        var after = _identity.Current!;
        Assert.NotEqual(before.Key, after.Key);
        Assert.False(_keys.Exists(before.Key));
        Assert.True(_keys.Exists(after.Key));
        Assert.Equal(after, Assert.Single(_store.Installations));
        Assert.True(after.CertificateExpiresAt > before.CertificateExpiresAt);
        Assert.StartsWith("Certificat renouvelé", report.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_echec_de_renouvellement_conserve_l_ancien_certificat_et_supprime_la_nouvelle_cle()
    {
        var before = await EnrollAsync();
        _time.Advance(TimeSpan.FromDays(80));

        var report = await _job.ExecuteAsync(_cancellation);

        Assert.Equal(before, _identity.Current);
        Assert.Equal([before.Key.Name], _keys.Names);
        Assert.Equal("Renouvellement à retenter ; l'ancien certificat reste valide.", report.Summary);
    }

    [Fact]
    public async Task Une_revocation_signalee_au_renouvellement_est_enregistree()
    {
        await EnrollAsync();
        _time.Advance(TimeSpan.FromDays(80));
        _edge.OnRenew = _ => new(null, new TransportFailure(TransportFailureKind.Unauthorized, 401, IdentityState.RevokedCode));

        await _job.ExecuteAsync(_cancellation);

        Assert.Equal(InstallationStatus.Revoked, _identity.Current!.Status);
        Assert.Equal(InstallationStatus.Revoked, Assert.Single(_store.Installations).Status);
    }

    [Fact]
    public async Task Le_travail_reprend_une_demande_dont_la_reponse_a_ete_perdue()
    {
        _enrollmentServer.DropNextEnrollmentResponse = true;
        await EnrollAsync();

        var report = await _job.ExecuteAsync(_cancellation);

        Assert.NotNull(_identity.Current);
        Assert.Contains(report.Warnings, w => w.StartsWith("Demande d'enrôlement : Poste enrôlé après reprise", StringComparison.Ordinal));
    }
}
