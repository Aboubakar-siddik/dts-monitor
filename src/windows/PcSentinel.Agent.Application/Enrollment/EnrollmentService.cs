using System.Buffers.Text;
using System.Text;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Application.Enrollment;

/// <summary>Issue d'une opération d'enrôlement.</summary>
public enum EnrollmentResultKind
{
    /// <summary>Installation enregistrée et active.</summary>
    Enrolled,

    /// <summary>Serveur vérifié, prêt à recevoir le code.</summary>
    ServerTrusted,

    /// <summary>Réponse non reçue : la demande est conservée et sera reprise avec preuve.</summary>
    Pending,

    /// <summary>Certificat du serveur non conforme à l'empreinte : rien n'a été transmis.</summary>
    ServerUntrusted,

    /// <summary>Serveur injoignable ; rien de sensible n'a été transmis.</summary>
    ServerUnreachable,

    /// <summary>Demande refusée ou expirée : un nouveau code est nécessaire.</summary>
    Refused,

    /// <summary>Réponse du serveur non conforme (certificat ou politique) : demande abandonnée.</summary>
    InvalidResponse,
}

/// <summary>Résultat présenté au technicien.</summary>
/// <param name="Kind">Issue.</param>
/// <param name="Message">Message lisible, sans secret.</param>
/// <param name="Installation">Installation enregistrée, le cas échéant.</param>
/// <param name="Code">Code d'erreur du serveur, le cas échéant.</param>
public sealed record EnrollmentResult(EnrollmentResultKind Kind, string Message, InstallationRecord? Installation = null, string? Code = null);

/// <summary>
/// Enrôlement de l'agent (A2, A3, E1) : vérification du serveur avant le code, clé non exportable, demande enregistrée
/// avant envoi, reprise avec preuve fraîche si la réponse est perdue, jamais de double installation, code jamais conservé.
/// </summary>
public sealed class EnrollmentService : IDisposable
{
    private readonly IEnrollmentClient _client;
    private readonly IMachineKeyStore _keys;
    private readonly IIdentityStore _store;
    private readonly IdentityState _identity;
    private readonly CollectionPolicyHolder _policy;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _exclusive = new(1, 1);

    /// <summary>Crée le service.</summary>
    /// <param name="client">Client d'enrôlement.</param>
    /// <param name="keys">Magasin de clés.</param>
    /// <param name="store">Stockage de l'identité.</param>
    /// <param name="identity">Installation courante.</param>
    /// <param name="policy">Politique en vigueur.</param>
    /// <param name="timeProvider">Horloge.</param>
    public EnrollmentService(IEnrollmentClient client, IMachineKeyStore keys, IIdentityStore store, IdentityState identity, CollectionPolicyHolder policy, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _client = client;
        _keys = keys;
        _store = store;
        _identity = identity;
        _policy = policy;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public void Dispose() => _exclusive.Dispose();

    /// <summary>Vérifie le serveur et son empreinte avant la saisie du code.</summary>
    /// <param name="address">Adresse du serveur.</param>
    /// <param name="trust">Empreinte de confiance.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Serveur reconnu, non reconnu ou injoignable.</returns>
    public async Task<EnrollmentResult> CheckServerAsync(EdgeAddress address, TrustFingerprint trust, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        var failure = await _client.VerifyServerAsync(address, trust, cancellationToken).ConfigureAwait(false);
        return failure switch
        {
            null => new EnrollmentResult(EnrollmentResultKind.ServerTrusted, "Serveur reconnu : l'empreinte correspond."),
            { Kind: TransportFailureKind.UntrustedServer } => new EnrollmentResult(
                EnrollmentResultKind.ServerUntrusted,
                "Le certificat du serveur ne correspond pas à l'empreinte fournie : connexion refusée, aucun code transmis."),
            _ => new EnrollmentResult(EnrollmentResultKind.ServerUnreachable, $"Serveur injoignable ({failure.Describe()})."),
        };
    }

    /// <summary>Enrôle l'agent avec un code d'invitation.</summary>
    /// <param name="address">Adresse du serveur.</param>
    /// <param name="trust">Empreinte de confiance.</param>
    /// <param name="invitationCode">Code temporaire ; il n'est ni conservé ni journalisé.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat.</returns>
    public async Task<EnrollmentResult> EnrollAsync(EdgeAddress address, TrustFingerprint trust, string invitationCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (string.IsNullOrWhiteSpace(invitationCode) || invitationCode.Length > 512)
        {
            throw new ArgumentException("Le code d'invitation doit comporter de 1 à 512 caractères.", nameof(invitationCode));
        }

        await _exclusive.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var previous = await ResumeCoreAsync(cancellationToken).ConfigureAwait(false);
            if (previous is { Kind: EnrollmentResultKind.Enrolled or EnrollmentResultKind.Pending })
            {
                // Une demande antérieure a peut-être abouti : ne jamais en créer une seconde tant qu'elle n'est pas tranchée.
                return previous with { Message = previous.Message + " Le nouveau code n'a pas été utilisé." };
            }

            var check = await CheckServerAsync(address, trust, cancellationToken).ConfigureAwait(false);
            if (check.Kind != EnrollmentResultKind.ServerTrusted)
            {
                return check;
            }

            var key = _keys.CreateKey();
            PendingEnrollment pending;
            string certificateRequest;
            try
            {
                var requestId = Guid.CreateVersion7();
                certificateRequest = _keys.CreateCertificateRequest(key, requestId);
                pending = new PendingEnrollment(requestId, address, trust, key, _timeProvider.GetUtcNow().ToUniversalTime());
                await _store.SavePendingAsync(pending, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                _keys.Delete(key);
                throw;
            }

            var response = await _client.EnrollAsync(
                address,
                trust,
                new EnrollmentRequestDto { RequestId = pending.RequestId, InvitationCode = invitationCode, CertificateRequest = certificateRequest },
                cancellationToken).ConfigureAwait(false);
            return await ConcludeAsync(pending, response, resuming: false).ConfigureAwait(false);
        }
        finally
        {
            _exclusive.Release();
        }
    }

    /// <summary>Reprend une demande dont la réponse a été perdue (au démarrage et périodiquement).</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat, ou <see langword="null"/> si aucune demande n'est en attente.</returns>
    public async Task<EnrollmentResult?> ResumePendingAsync(CancellationToken cancellationToken)
    {
        await _exclusive.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ResumeCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _exclusive.Release();
        }
    }

    private async Task<EnrollmentResult?> ResumeCoreAsync(CancellationToken cancellationToken)
    {
        var pending = await _store.GetPendingAsync(cancellationToken).ConfigureAwait(false);
        if (pending is null)
        {
            return null;
        }

        if (_timeProvider.GetUtcNow() - pending.CreatedAt > IdentityRules.PendingLifetime)
        {
            return await AbandonAsync(pending, EnrollmentResultKind.Refused, "Demande d'enrôlement expirée : un nouveau code est nécessaire.", null).ConfigureAwait(false);
        }

        if (!_keys.Exists(pending.Key))
        {
            return await AbandonAsync(pending, EnrollmentResultKind.Refused, "Clé de la demande introuvable : un nouveau code est nécessaire.", null).ConfigureAwait(false);
        }

        var challenge = await _client.RequestChallengeAsync(pending.Address, pending.Trust, pending.RequestId, cancellationToken).ConfigureAwait(false);
        if (challenge.Value is not { } issued)
        {
            return await HandleFailureAsync(pending, challenge.Failure!).ConfigureAwait(false);
        }

        if (issued.RequestId != pending.RequestId)
        {
            return new EnrollmentResult(EnrollmentResultKind.Pending, "Défi reçu pour une autre demande : reprise différée.");
        }

        string proof;
        try
        {
            var text = IdentityRules.ResumeProofText(pending.RequestId, issued.Challenge, pending.Trust);
            proof = Base64Url.EncodeToString(_keys.Sign(pending.Key, Encoding.UTF8.GetBytes(text)));
        }
        catch (ArgumentException)
        {
            return new EnrollmentResult(EnrollmentResultKind.Pending, "Défi reçu non conforme : reprise différée.");
        }

        var response = await _client.ResumeAsync(
            pending.Address,
            pending.Trust,
            new ResumeRequestDto { RequestId = pending.RequestId, Challenge = issued.Challenge, Proof = proof },
            cancellationToken).ConfigureAwait(false);
        return await ConcludeAsync(pending, response, resuming: true).ConfigureAwait(false);
    }

    private async Task<EnrollmentResult> ConcludeAsync(PendingEnrollment pending, EdgeResponse<EnrollmentDto> response, bool resuming)
    {
        if (response.Value is not { } enrollment)
        {
            return await HandleFailureAsync(pending, response.Failure!).ConfigureAwait(false);
        }

        var decision = CollectionPolicy.LocalDefault.Evaluate(
            enrollment.Policy.Revision, enrollment.Policy.HeartbeatSeconds, enrollment.Policy.SampleSeconds, enrollment.Policy.InventoryHours);
        CertificateInfo certificate;
        try
        {
            if (enrollment.RequestId != pending.RequestId || enrollment.InstallationId == Guid.Empty || !decision.Applied)
            {
                throw new CertificateMismatchException("Réponse d'enrôlement incohérente.");
            }

            certificate = _keys.InspectCertificate(pending.Key, enrollment.Certificate);
        }
        catch (CertificateMismatchException exception)
        {
            return await AbandonAsync(pending, EnrollmentResultKind.InvalidResponse, $"Réponse du serveur refusée : {exception.Message}", null).ConfigureAwait(false);
        }

        var installation = new InstallationRecord(
            enrollment.InstallationId,
            enrollment.OrganizationId,
            enrollment.EdgeId,
            enrollment.AssetId,
            pending.Address,
            pending.Trust,
            pending.Key,
            enrollment.Certificate,
            certificate.NotAfter,
            InstallationStatus.Active,
            _timeProvider.GetUtcNow().ToUniversalTime());

        var previous = _identity.Current;
        await _store.CompleteAsync(pending.RequestId, installation, decision.Effective, CancellationToken.None).ConfigureAwait(false);
        _identity.Set(installation);
        _policy.Reset(decision.Effective);
        if (previous is not null && previous.Key != installation.Key)
        {
            _keys.Delete(previous.Key);
        }

        var how = resuming ? "après reprise de la demande" : "directement";
        return new EnrollmentResult(
            EnrollmentResultKind.Enrolled,
            $"Poste enrôlé {how} : bien {enrollment.AssetNumber}, clé {(installation.Key.Protection == KeyProtection.Tpm ? "protégée par la puce TPM" : "logicielle non exportable")}.",
            installation);
    }

    private async Task<EnrollmentResult> HandleFailureAsync(PendingEnrollment pending, TransportFailure failure)
    {
        switch (failure.Kind)
        {
            case TransportFailureKind.Unauthorized:
            case TransportFailureKind.Forbidden:
            case TransportFailureKind.NotFound:
            case TransportFailureKind.RequestRejected when failure.Code != "CHALLENGE_EXPIRED":
                return await AbandonAsync(pending, EnrollmentResultKind.Refused, $"Demande refusée par le serveur ({failure.Describe()}) : un nouveau code est nécessaire.", failure.Code).ConfigureAwait(false);
            case TransportFailureKind.UntrustedServer:
                return new EnrollmentResult(EnrollmentResultKind.ServerUntrusted, "Le certificat du serveur ne correspond plus à l'empreinte : demande conservée, aucune donnée transmise.", Code: failure.Code);
            default:
                return new EnrollmentResult(EnrollmentResultKind.Pending, $"Réponse non reçue ({failure.Describe()}) : la demande sera reprise automatiquement avec preuve.", Code: failure.Code);
        }
    }

    private async Task<EnrollmentResult> AbandonAsync(PendingEnrollment pending, EnrollmentResultKind kind, string message, string? code)
    {
        await _store.AbandonPendingAsync(pending.RequestId, CancellationToken.None).ConfigureAwait(false);
        _keys.Delete(pending.Key);
        return new EnrollmentResult(kind, message, Code: code);
    }
}
