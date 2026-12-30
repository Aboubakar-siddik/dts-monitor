using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Application.Enrollment;

/// <summary>Informations lues dans un certificat délivré par le serveur.</summary>
/// <param name="NotBefore">Début de validité.</param>
/// <param name="NotAfter">Échéance.</param>
/// <param name="Thumbprint">Empreinte SHA-256 du certificat.</param>
public sealed record CertificateInfo(DateTimeOffset NotBefore, DateTimeOffset NotAfter, string Thumbprint);

/// <summary>Le certificat reçu ne correspond pas à la clé de l'agent ou est illisible.</summary>
public sealed class CertificateMismatchException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public CertificateMismatchException()
    {
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    public CertificateMismatchException(string message)
        : base(message)
    {
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause.</param>
    public CertificateMismatchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Magasin de clés non exportables (A2) : la clé privée ne quitte jamais Windows ni la puce TPM.</summary>
public interface IMachineKeyStore
{
    /// <summary>Crée une clé ECDSA P-256 non exportable, dans la puce TPM si possible.</summary>
    /// <returns>Référence de la clé.</returns>
    KeyReference CreateKey();

    /// <summary>Crée une demande de certificat PKCS#10 (PEM) signée par la clé.</summary>
    /// <param name="key">Clé.</param>
    /// <param name="subjectId">Identifiant placé dans le sujet (le serveur fixe le sujet définitif).</param>
    /// <returns>Demande au format PEM.</returns>
    string CreateCertificateRequest(KeyReference key, Guid subjectId);

    /// <summary>Signe des données (ECDSA P-256, SHA-256, format IEEE P1363).</summary>
    /// <param name="key">Clé.</param>
    /// <param name="data">Données.</param>
    /// <returns>Signature de 64 octets.</returns>
    byte[] Sign(KeyReference key, ReadOnlySpan<byte> data);

    /// <summary>Indique si la clé existe encore.</summary>
    /// <param name="key">Clé.</param>
    /// <returns><see langword="true"/> si elle existe.</returns>
    bool Exists(KeyReference key);

    /// <summary>Supprime la clé ; sans effet si elle n'existe plus.</summary>
    /// <param name="key">Clé.</param>
    void Delete(KeyReference key);

    /// <summary>Lit un certificat PEM et vérifie qu'il porte la clé publique de <paramref name="key"/>.</summary>
    /// <param name="key">Clé attendue.</param>
    /// <param name="certificatePem">Certificat suivi de sa chaîne.</param>
    /// <returns>Informations du certificat.</returns>
    /// <exception cref="CertificateMismatchException">Certificat illisible ou portant une autre clé.</exception>
    CertificateInfo InspectCertificate(KeyReference key, string certificatePem);
}

/// <summary>Conservation locale de l'identité (tables <c>installation</c>, <c>demande</c> et <c>politique</c>).</summary>
public interface IIdentityStore
{
    /// <summary>Installation courante (active ou révoquée), hors installations remplacées.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Installation, ou <see langword="null"/> si l'agent n'a jamais été enrôlé.</returns>
    Task<InstallationRecord?> GetCurrentAsync(CancellationToken cancellationToken);

    /// <summary>Demande en attente de réponse.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Demande, ou <see langword="null"/>.</returns>
    Task<PendingEnrollment?> GetPendingAsync(CancellationToken cancellationToken);

    /// <summary>Enregistre une demande avant son envoi.</summary>
    /// <param name="pending">Demande.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task SavePendingAsync(PendingEnrollment pending, CancellationToken cancellationToken);

    /// <summary>Abandonne une demande.</summary>
    /// <param name="requestId">Référence de la demande.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task AbandonPendingAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Enregistre atomiquement l'aboutissement : nouvelle installation active, installation précédente remplacée,
    /// demande terminée et politique initiale active.
    /// </summary>
    /// <param name="requestId">Référence de la demande.</param>
    /// <param name="installation">Nouvelle installation.</param>
    /// <param name="policy">Politique initiale.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task CompleteAsync(Guid requestId, InstallationRecord installation, CollectionPolicy policy, CancellationToken cancellationToken);

    /// <summary>Passe une installation à l'état révoqué.</summary>
    /// <param name="installationId">Installation.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task MarkRevokedAsync(Guid installationId, CancellationToken cancellationToken);

    /// <summary>Remplace la clé et le certificat après renouvellement.</summary>
    /// <param name="installationId">Installation.</param>
    /// <param name="key">Nouvelle clé.</param>
    /// <param name="certificatePem">Nouveau certificat.</param>
    /// <param name="expiresAt">Échéance.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task ReplaceCertificateAsync(Guid installationId, KeyReference key, string certificatePem, DateTimeOffset expiresAt, CancellationToken cancellationToken);
}

/// <summary>Opérations d'enrôlement, sans certificat client, avec vérification de l'empreinte du serveur.</summary>
public interface IEnrollmentClient
{
    /// <summary>Établit une connexion TLS et vérifie l'empreinte, sans rien transmettre de sensible.</summary>
    /// <param name="address">Adresse du serveur.</param>
    /// <param name="trust">Ancre de confiance.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns><see langword="null"/> si le serveur est joignable et digne de confiance, sinon l'échec.</returns>
    Task<TransportFailure?> VerifyServerAsync(EdgeAddress address, TrustFingerprint trust, CancellationToken cancellationToken);

    /// <summary>Envoie la demande d'enrôlement.</summary>
    /// <param name="address">Adresse du serveur.</param>
    /// <param name="trust">Ancre de confiance.</param>
    /// <param name="request">Demande.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat de l'enrôlement.</returns>
    Task<EdgeResponse<EnrollmentDto>> EnrollAsync(EdgeAddress address, TrustFingerprint trust, EnrollmentRequestDto request, CancellationToken cancellationToken);

    /// <summary>Demande un défi de reprise.</summary>
    /// <param name="address">Adresse du serveur.</param>
    /// <param name="trust">Ancre de confiance.</param>
    /// <param name="requestId">Référence de la demande.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Défi.</returns>
    Task<EdgeResponse<ChallengeDto>> RequestChallengeAsync(EdgeAddress address, TrustFingerprint trust, Guid requestId, CancellationToken cancellationToken);

    /// <summary>Reprend une demande avec preuve de possession.</summary>
    /// <param name="address">Adresse du serveur.</param>
    /// <param name="trust">Ancre de confiance.</param>
    /// <param name="request">Reprise.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat de l'enrôlement.</returns>
    Task<EdgeResponse<EnrollmentDto>> ResumeAsync(EdgeAddress address, TrustFingerprint trust, ResumeRequestDto request, CancellationToken cancellationToken);
}
