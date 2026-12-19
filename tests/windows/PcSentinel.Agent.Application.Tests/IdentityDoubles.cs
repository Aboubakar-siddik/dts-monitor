using System.Security.Cryptography;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Application.Tests;

/// <summary>Magasin de clés en mémoire, avec de vraies clés ECDSA P-256 logicielles (signatures vérifiables).</summary>
internal sealed class MemoryKeyStore : IMachineKeyStore, IDisposable
{
    private readonly Dictionary<string, ECDsa> _keys = [];

    public int Created { get; private set; }

    public IReadOnlyCollection<string> Names => _keys.Keys;

    public KeyReference CreateKey()
    {
        Created++;
        var name = $"cle-{Created}";
        _keys[name] = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new KeyReference(name, KeyProtection.Tpm);
    }

    public string CreateCertificateRequest(KeyReference key, Guid subjectId) => $"CSR:{key.Name}:{subjectId}";

    public byte[] Sign(KeyReference key, ReadOnlySpan<byte> data) =>
        _keys[key.Name].SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public bool Verify(KeyReference key, byte[] data, byte[] signature) =>
        _keys[key.Name].VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public bool Exists(KeyReference key) => _keys.ContainsKey(key.Name);

    public void Delete(KeyReference key)
    {
        if (_keys.Remove(key.Name, out var ecdsa))
        {
            ecdsa.Dispose();
        }
    }

    /// <summary>Certificat fictif « CERT:{clé}:{échéance} » : la correspondance avec la clé est vérifiée.</summary>
    public CertificateInfo InspectCertificate(KeyReference key, string certificatePem)
    {
        var parts = certificatePem.Split(':');
        if (parts.Length != 3 || parts[0] != "CERT" || parts[1] != key.Name)
        {
            throw new CertificateMismatchException("Le certificat reçu porte une autre clé que celle de l'agent.");
        }

        var notAfter = DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture));
        return new CertificateInfo(notAfter.AddDays(-120), notAfter, "EMPREINTE");
    }

    public static string CertificateFor(string csr, DateTimeOffset notAfter) =>
        $"CERT:{csr.Split(':')[1]}:{notAfter.ToUnixTimeSeconds()}";

    public void Dispose()
    {
        foreach (var key in _keys.Values)
        {
            key.Dispose();
        }
    }
}

/// <summary>Stockage d'identité en mémoire, au comportement identique au stockage SQLite.</summary>
internal sealed class MemoryIdentityStore : IIdentityStore
{
    public List<InstallationRecord> Installations { get; } = [];

    public Dictionary<Guid, (PendingEnrollment Request, string Status)> Requests { get; } = [];

    public List<CollectionPolicy> Policies { get; } = [];

    public Task<InstallationRecord?> GetCurrentAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Installations.LastOrDefault(i => i.Status != InstallationStatus.Retired));

    public Task<PendingEnrollment?> GetPendingAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Requests.Values.Where(r => r.Status == "pending").Select(r => r.Request).LastOrDefault());

    public Task SavePendingAsync(PendingEnrollment pending, CancellationToken cancellationToken)
    {
        Requests.Add(pending.RequestId, (pending, "pending"));
        return Task.CompletedTask;
    }

    public Task AbandonPendingAsync(Guid requestId, CancellationToken cancellationToken)
    {
        Requests[requestId] = (Requests[requestId].Request, "abandoned");
        return Task.CompletedTask;
    }

    public Task CompleteAsync(Guid requestId, InstallationRecord installation, CollectionPolicy policy, CancellationToken cancellationToken)
    {
        for (var index = 0; index < Installations.Count; index++)
        {
            Installations[index] = Installations[index] with { Status = InstallationStatus.Retired };
        }

        Installations.Add(installation);
        Requests[requestId] = (Requests[requestId].Request, "completed");
        Policies.Add(policy);
        return Task.CompletedTask;
    }

    public Task MarkRevokedAsync(Guid installationId, CancellationToken cancellationToken)
    {
        var index = Installations.FindIndex(i => i.Id == installationId);
        Installations[index] = Installations[index] with { Status = InstallationStatus.Revoked };
        return Task.CompletedTask;
    }

    public Task ReplaceCertificateAsync(Guid installationId, KeyReference key, string certificatePem, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var index = Installations.FindIndex(i => i.Id == installationId);
        Installations[index] = Installations[index] with { Key = key, CertificatePem = certificatePem, CertificateExpiresAt = expiresAt };
        return Task.CompletedTask;
    }
}

/// <summary>Serveur d'enrôlement simulé : vérifie les preuves de reprise avec la clé de la demande.</summary>
internal sealed class ScriptedEnrollmentClient(MemoryKeyStore keys, TimeProvider time) : IEnrollmentClient
{
    private readonly Dictionary<Guid, (string Csr, EnrollmentDto? Result)> _requests = [];
    private readonly Dictionary<string, Guid> _challenges = [];

    public TransportFailure? ServerFailure { get; set; }

    public bool DropNextEnrollmentResponse { get; set; }

    public bool ForgetRequests { get; set; }

    public HashSet<string> ValidCodes { get; } = ["CODE-VALIDE"];

    public int EnrollCalls { get; private set; }

    public int InstallationsCreated { get; private set; }

    public string? CertificateOverride { get; set; }

    public List<(PendingKey Key, bool Verified)> Proofs { get; } = [];

    public Task<TransportFailure?> VerifyServerAsync(EdgeAddress address, TrustFingerprint trust, CancellationToken cancellationToken) =>
        Task.FromResult(ServerFailure);

    public Task<EdgeResponse<EnrollmentDto>> EnrollAsync(EdgeAddress address, TrustFingerprint trust, EnrollmentRequestDto request, CancellationToken cancellationToken)
    {
        EnrollCalls++;
        if (!ValidCodes.Remove(request.InvitationCode))
        {
            return Task.FromResult(new EdgeResponse<EnrollmentDto>(null, new TransportFailure(TransportFailureKind.Forbidden, 403, "INVITATION_INVALID")));
        }

        InstallationsCreated++;
        var result = new EnrollmentDto
        {
            RequestId = request.RequestId,
            InstallationId = Guid.CreateVersion7(),
            OrganizationId = Guid.NewGuid(),
            EdgeId = Guid.NewGuid(),
            AssetId = Guid.NewGuid(),
            AssetNumber = "GAR-PC-0001",
            Certificate = CertificateOverride ?? MemoryKeyStore.CertificateFor(request.CertificateRequest, time.GetUtcNow().AddDays(120)),
            Policy = new CollectionPolicyDto { Revision = 1, HeartbeatSeconds = 30, SampleSeconds = 60, InventoryHours = 24 },
        };
        _requests[request.RequestId] = (request.CertificateRequest, result);
        if (DropNextEnrollmentResponse)
        {
            DropNextEnrollmentResponse = false;
            return Task.FromResult(new EdgeResponse<EnrollmentDto>(null, new TransportFailure(TransportFailureKind.Unreachable)));
        }

        return Task.FromResult(new EdgeResponse<EnrollmentDto>(result, null));
    }

    public Task<EdgeResponse<ChallengeDto>> RequestChallengeAsync(EdgeAddress address, TrustFingerprint trust, Guid requestId, CancellationToken cancellationToken)
    {
        if (ForgetRequests || !_requests.ContainsKey(requestId))
        {
            return Task.FromResult(new EdgeResponse<ChallengeDto>(null, new TransportFailure(TransportFailureKind.NotFound, 404, "REQUEST_UNKNOWN")));
        }

        var challenge = System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        _challenges[challenge] = requestId;
        return Task.FromResult(new EdgeResponse<ChallengeDto>(new ChallengeDto { RequestId = requestId, Challenge = challenge, ExpiresAt = time.GetUtcNow().AddMinutes(2) }, null));
    }

    public Task<EdgeResponse<EnrollmentDto>> ResumeAsync(EdgeAddress address, TrustFingerprint trust, ResumeRequestDto request, CancellationToken cancellationToken)
    {
        if (!_challenges.Remove(request.Challenge, out var owner) || owner != request.RequestId)
        {
            return Task.FromResult(new EdgeResponse<EnrollmentDto>(null, new TransportFailure(TransportFailureKind.RequestRejected, 422, "CHALLENGE_EXPIRED")));
        }

        var key = new KeyReference(_requests[request.RequestId].Csr.Split(':')[1], KeyProtection.Tpm);
        var text = System.Text.Encoding.UTF8.GetBytes(Domain.Identity.IdentityRules.ResumeProofText(request.RequestId, request.Challenge, trust));
        var verified = keys.Verify(key, text, System.Buffers.Text.Base64Url.DecodeFromChars(request.Proof));
        Proofs.Add((new PendingKey(key.Name), verified));
        return Task.FromResult(verified
            ? new EdgeResponse<EnrollmentDto>(_requests[request.RequestId].Result, null)
            : new EdgeResponse<EnrollmentDto>(null, new TransportFailure(TransportFailureKind.RequestRejected, 422, "PROOF_INVALID")));
    }

    internal sealed record PendingKey(string Name);
}
