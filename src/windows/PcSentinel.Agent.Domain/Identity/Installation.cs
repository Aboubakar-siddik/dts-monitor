using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Domain.Identity;

/// <summary>État d'une installation de l'agent.</summary>
public enum InstallationStatus
{
    /// <summary>Installation en service.</summary>
    Active,

    /// <summary>Révoquée par le serveur : collecte et envoi suspendus.</summary>
    Revoked,

    /// <summary>Remplacée par un réenrôlement.</summary>
    Retired,
}

/// <summary>Protection de la clé privée de l'installation.</summary>
public enum KeyProtection
{
    /// <summary>Clé créée et utilisée dans la puce TPM.</summary>
    Tpm,

    /// <summary>Clé non exportable du fournisseur logiciel de Windows (aucune puce TPM utilisable).</summary>
    Software,
}

/// <summary>Référence d'une clé non exportable dans le magasin de clés Windows (jamais la clé elle-même).</summary>
/// <param name="Name">Nom de la clé.</param>
/// <param name="Protection">Protection obtenue.</param>
public sealed record KeyReference(string Name, KeyProtection Protection)
{
    /// <summary>Forme enregistrée en base, par exemple <c>tpm:PcSentinel-…</c>.</summary>
    /// <returns>Texte de la référence.</returns>
    public string Serialize() => (Protection == KeyProtection.Tpm ? "tpm:" : "sw:") + Name;

    /// <summary>Relit une référence enregistrée.</summary>
    /// <param name="text">Texte enregistré.</param>
    /// <returns>Référence.</returns>
    public static KeyReference Deserialize(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (text.StartsWith("tpm:", StringComparison.Ordinal))
        {
            return new KeyReference(text[4..], KeyProtection.Tpm);
        }

        return text.StartsWith("sw:", StringComparison.Ordinal)
            ? new KeyReference(text[3..], KeyProtection.Software)
            : throw new FormatException("Référence de clé inconnue.");
    }
}

/// <summary>Installation enregistrée auprès d'un serveur local.</summary>
/// <param name="Id">Identifiant attribué par le serveur.</param>
/// <param name="OrganizationId">Organisation.</param>
/// <param name="EdgeId">Serveur local.</param>
/// <param name="AssetId">Bien rattaché.</param>
/// <param name="Address">Adresse du serveur.</param>
/// <param name="Trust">Ancre de confiance du serveur.</param>
/// <param name="Key">Clé de l'installation.</param>
/// <param name="CertificatePem">Certificat et chaîne, en PEM.</param>
/// <param name="CertificateExpiresAt">Échéance du certificat.</param>
/// <param name="Status">État.</param>
/// <param name="CreatedAt">Date d'enregistrement.</param>
public sealed record InstallationRecord(
    Guid Id,
    Guid OrganizationId,
    Guid EdgeId,
    Guid AssetId,
    EdgeAddress Address,
    TrustFingerprint Trust,
    KeyReference Key,
    string CertificatePem,
    DateTimeOffset CertificateExpiresAt,
    InstallationStatus Status,
    DateTimeOffset CreatedAt);

/// <summary>Demande d'enrôlement enregistrée avant envoi, pour pouvoir la reprendre si la réponse est perdue.</summary>
/// <param name="RequestId">Référence stable de la demande.</param>
/// <param name="Address">Adresse du serveur.</param>
/// <param name="Trust">Ancre de confiance du serveur.</param>
/// <param name="Key">Clé de la demande.</param>
/// <param name="CreatedAt">Date de création.</param>
public sealed record PendingEnrollment(Guid RequestId, EdgeAddress Address, TrustFingerprint Trust, KeyReference Key, DateTimeOffset CreatedAt);

/// <summary>Règles de l'identité de l'agent.</summary>
public static class IdentityRules
{
    /// <summary>Délai avant échéance à partir duquel le certificat est renouvelé (architecture de sécurité 2.11).</summary>
    public static readonly TimeSpan RenewalWindow = TimeSpan.FromDays(45);

    /// <summary>Durée maximale de validité d'une demande non aboutie avant abandon.</summary>
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromDays(7);

    /// <summary>Préfixe du texte signé pour une reprise d'enrôlement (E1).</summary>
    public const string ResumeProofPrefix = "PCS-ENROLLMENT-RESUME-V1";

    /// <summary>Texte signé pour prouver la possession de la clé initiale lors d'une reprise (E1).</summary>
    /// <param name="requestId">Référence de la demande.</param>
    /// <param name="challenge">Défi délivré par le serveur.</param>
    /// <param name="trust">Ancre de confiance utilisée par l'agent.</param>
    /// <returns>Texte canonique, lignes séparées par « \n ».</returns>
    public static string ResumeProofText(Guid requestId, string challenge, TrustFingerprint trust)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(challenge);
        if (challenge.Length != 43 || !challenge.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new ArgumentException("Le défi doit comporter 43 caractères base64url.", nameof(challenge));
        }

        return $"{ResumeProofPrefix}\n{requestId:D}\n{challenge}\n{trust.Value}";
    }

    /// <summary>Indique si le certificat doit être renouvelé.</summary>
    /// <param name="expiresAt">Échéance du certificat.</param>
    /// <param name="now">Date courante en UTC.</param>
    /// <returns><see langword="true"/> à partir de 45 jours avant l'échéance.</returns>
    public static bool IsRenewalDue(DateTimeOffset expiresAt, DateTimeOffset now) =>
        Observation.EnsureUtc(now, nameof(now)) >= expiresAt - RenewalWindow;
}
