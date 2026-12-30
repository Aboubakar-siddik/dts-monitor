namespace DtsMonitor.Contracts.Agent;

/// <summary>Demande d'enrôlement (schéma <c>EnrollmentRequest</c>).</summary>
public sealed record EnrollmentRequestDto
{
    /// <summary>Référence stable de la demande, réutilisée en cas de reprise.</summary>
    public required Guid RequestId { get; init; }

    /// <summary>Code d'invitation temporaire ; jamais conservé par l'agent.</summary>
    public required string InvitationCode { get; init; }

    /// <summary>Demande de certificat au format PEM.</summary>
    public required string CertificateRequest { get; init; }
}

/// <summary>Reprise d'une demande d'enrôlement (schéma <c>ResumeRequest</c>).</summary>
public sealed record ResumeRequestDto
{
    /// <summary>Référence de la demande initiale.</summary>
    public required Guid RequestId { get; init; }

    /// <summary>Défi obtenu auprès du serveur (base64url, 32 octets).</summary>
    public required string Challenge { get; init; }

    /// <summary>Signature ECDSA P-256 (IEEE P1363, base64url) prouvant la possession de la clé initiale.</summary>
    public required string Proof { get; init; }
}

/// <summary>Résultat d'un enrôlement (schéma <c>Enrollment</c>).</summary>
public sealed record EnrollmentDto
{
    /// <summary>Référence de la demande.</summary>
    public required Guid RequestId { get; init; }

    /// <summary>Identifiant attribué à l'installation.</summary>
    public required Guid InstallationId { get; init; }

    /// <summary>Organisation de rattachement.</summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>Serveur local ayant enregistré l'installation.</summary>
    public required Guid EdgeId { get; init; }

    /// <summary>Identifiant du bien rattaché.</summary>
    public required Guid AssetId { get; init; }

    /// <summary>Numéro d'inventaire lisible.</summary>
    public required string AssetNumber { get; init; }

    /// <summary>Certificat délivré au format PEM, suivi de la chaîne de l'autorité.</summary>
    public required string Certificate { get; init; }

    /// <summary>Politique de collecte initiale.</summary>
    public required CollectionPolicyDto Policy { get; init; }
}

/// <summary>Demande de défi de reprise (schéma <c>ChallengeRequest</c>).</summary>
public sealed record ChallengeRequestDto
{
    /// <summary>Référence de la demande à reprendre.</summary>
    public required Guid RequestId { get; init; }
}

/// <summary>Défi de reprise à usage unique (schéma <c>Challenge</c>).</summary>
public sealed record ChallengeDto
{
    /// <summary>Référence de la demande.</summary>
    public required Guid RequestId { get; init; }

    /// <summary>Défi aléatoire (base64url, 32 octets).</summary>
    public required string Challenge { get; init; }

    /// <summary>Échéance du défi.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }
}

/// <summary>Demande de renouvellement du certificat (schéma <c>RenewalRequest</c>).</summary>
public sealed record RenewalRequestDto
{
    /// <summary>Demande PKCS#10 au format PEM pour une nouvelle clé.</summary>
    public required string CertificateRequest { get; init; }
}

/// <summary>Certificat renouvelé (schéma <c>RenewedCertificate</c>).</summary>
public sealed record RenewedCertificateDto
{
    /// <summary>Nouveau certificat au format PEM, suivi de la chaîne de l'autorité.</summary>
    public required string Certificate { get; init; }
}
