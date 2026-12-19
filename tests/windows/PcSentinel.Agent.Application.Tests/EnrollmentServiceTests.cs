using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Domain.Policies;

namespace PcSentinel.Agent.Application.Tests;

public sealed class EnrollmentServiceTests : IDisposable
{
    private static readonly EdgeAddress Address = EdgeAddress.Parse("https://192.168.1.10:8443");
    private static readonly TrustFingerprint Trust = TrustFingerprint.Parse(new string('A', 64));

    private readonly FakeTimeProvider _time = new(Contexts.Moment);
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;
    private readonly MemoryKeyStore _keys = new();
    private readonly MemoryIdentityStore _store = new();
    private readonly ScriptedEnrollmentClient _server;
    private readonly IdentityState _identity;
    private readonly CollectionPolicyHolder _policy = new();
    private readonly EnrollmentService _service;

    public EnrollmentServiceTests()
    {
        _server = new ScriptedEnrollmentClient(_keys, _time);
        _identity = new IdentityState(_store);
        _service = new EnrollmentService(_server, _keys, _store, _identity, _policy, _time);
    }

    public void Dispose()
    {
        _service.Dispose();
        _keys.Dispose();
    }

    [Fact]
    public async Task Un_serveur_non_reconnu_est_refuse_avant_toute_transmission_du_code()
    {
        _server.ServerFailure = new TransportFailure(TransportFailureKind.UntrustedServer);

        var result = await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);

        Assert.Equal(EnrollmentResultKind.ServerUntrusted, result.Kind);
        Assert.Equal(0, _server.EnrollCalls);
        Assert.Equal(0, _keys.Created);
        Assert.Empty(_store.Requests);
    }

    [Fact]
    public async Task Un_enrolement_reussi_active_l_installation_et_la_politique_initiale()
    {
        var result = await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);

        Assert.Equal(EnrollmentResultKind.Enrolled, result.Kind);
        var installation = Assert.Single(_store.Installations);
        Assert.Equal(installation, _identity.Current);
        Assert.Equal(InstallationStatus.Active, installation.Status);
        Assert.Equal(Trust, installation.Trust);
        Assert.Equal(1, _policy.Current.Revision);
        Assert.Equal("completed", Assert.Single(_store.Requests.Values).Status);
        Assert.Contains("protégée par la puce TPM", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Une_reponse_perdue_est_reprise_avec_preuve_sans_double_installation()
    {
        _server.DropNextEnrollmentResponse = true;

        var lost = await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);
        var resumed = await _service.ResumePendingAsync(_cancellation);

        Assert.Equal(EnrollmentResultKind.Pending, lost.Kind);
        Assert.Equal(EnrollmentResultKind.Enrolled, resumed!.Kind);
        Assert.Equal(1, _server.InstallationsCreated);
        Assert.True(Assert.Single(_server.Proofs).Verified);
        Assert.Single(_store.Installations);
    }

    [Fact]
    public async Task Un_nouveau_code_n_est_pas_utilise_tant_qu_une_demande_peut_avoir_abouti()
    {
        _server.DropNextEnrollmentResponse = true;
        await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);
        _server.ValidCodes.Add("CODE-2");

        var result = await _service.EnrollAsync(Address, Trust, "CODE-2", _cancellation);

        Assert.Equal(EnrollmentResultKind.Enrolled, result.Kind);
        Assert.EndsWith("Le nouveau code n'a pas été utilisé.", result.Message, StringComparison.Ordinal);
        Assert.Equal(1, _server.EnrollCalls);
        Assert.Contains("CODE-2", _server.ValidCodes);
    }

    [Fact]
    public async Task Un_code_refuse_abandonne_la_demande_et_supprime_sa_cle()
    {
        var result = await _service.EnrollAsync(Address, Trust, "CODE-INCONNU", _cancellation);

        Assert.Equal(EnrollmentResultKind.Refused, result.Kind);
        Assert.Equal("INVITATION_INVALID", result.Code);
        Assert.Equal("abandoned", Assert.Single(_store.Requests.Values).Status);
        Assert.Empty(_keys.Names);
        Assert.Null(_identity.Current);
    }

    [Fact]
    public async Task Une_demande_inconnue_du_serveur_est_abandonnee_a_la_reprise()
    {
        _server.DropNextEnrollmentResponse = true;
        await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);
        _server.ForgetRequests = true;

        var resumed = await _service.ResumePendingAsync(_cancellation);

        Assert.Equal(EnrollmentResultKind.Refused, resumed!.Kind);
        Assert.Equal("REQUEST_UNKNOWN", resumed.Code);
        Assert.Empty(_keys.Names);
    }

    [Fact]
    public async Task Une_demande_trop_ancienne_est_abandonnee_sans_contacter_le_serveur()
    {
        _server.DropNextEnrollmentResponse = true;
        await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);
        _time.Advance(IdentityRules.PendingLifetime + TimeSpan.FromMinutes(1));

        var resumed = await _service.ResumePendingAsync(_cancellation);

        Assert.Equal(EnrollmentResultKind.Refused, resumed!.Kind);
        Assert.Empty(_server.Proofs);
    }

    [Fact]
    public async Task Un_certificat_portant_une_autre_cle_est_refuse()
    {
        _server.CertificateOverride = "CERT:cle-etrangere:1900000000";

        var result = await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);

        Assert.Equal(EnrollmentResultKind.InvalidResponse, result.Kind);
        Assert.Null(_identity.Current);
        Assert.Empty(_keys.Names);
    }

    [Fact]
    public async Task Un_reenrolement_remplace_l_installation_et_supprime_l_ancienne_cle()
    {
        await _service.EnrollAsync(Address, Trust, "CODE-VALIDE", _cancellation);
        var first = _identity.Current!;
        _policy.Apply(5, 30, 120, 24);
        await _identity.ReportRevokedAsync(_cancellation);
        _server.ValidCodes.Add("CODE-2");

        var result = await _service.EnrollAsync(Address, Trust, "CODE-2", _cancellation);

        Assert.Equal(EnrollmentResultKind.Enrolled, result.Kind);
        Assert.Equal([InstallationStatus.Retired, InstallationStatus.Active], _store.Installations.Select(i => i.Status));
        Assert.False(_keys.Exists(first.Key));
        Assert.Equal(1, _policy.Current.Revision);
    }

    [Fact]
    public async Task Un_code_vide_est_refuse_localement()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.EnrollAsync(Address, Trust, "  ", _cancellation));
    }
}
