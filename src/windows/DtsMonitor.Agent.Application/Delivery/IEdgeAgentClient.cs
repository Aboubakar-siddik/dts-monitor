using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Delivery;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Application.Delivery;

/// <summary>Nature d'un échec d'échange avec le serveur local, au niveau de la requête entière.</summary>
public enum TransportFailureKind
{
    /// <summary>Serveur injoignable ou connexion interrompue (y compris accusé perdu).</summary>
    Unreachable,

    /// <summary>Aucune réponse dans le délai imparti.</summary>
    Timeout,

    /// <summary>Certificat du serveur non conforme à l'empreinte de confiance (aucune exception admise).</summary>
    UntrustedServer,

    /// <summary>HTTP 429 : quota du serveur atteint.</summary>
    Throttled,

    /// <summary>HTTP 503 ou autre erreur 5xx : serveur temporairement indisponible.</summary>
    Unavailable,

    /// <summary>HTTP 401 : identité de l'agent absente, invalide ou révoquée.</summary>
    Unauthorized,

    /// <summary>HTTP 403 : opération non autorisée pour cette installation.</summary>
    Forbidden,

    /// <summary>HTTP 404 : installation ou ressource inconnue du serveur.</summary>
    NotFound,

    /// <summary>HTTP 400, 409, 413 ou 422 : requête refusée en bloc.</summary>
    RequestRejected,

    /// <summary>Réponse non conforme au contrat.</summary>
    InvalidResponse,
}

/// <summary>Échec d'un échange.</summary>
/// <param name="Kind">Nature de l'échec.</param>
/// <param name="StatusCode">Code HTTP, s'il y a eu une réponse.</param>
/// <param name="Code">Code d'erreur du serveur (Problem), s'il est lisible.</param>
/// <param name="RetryAfter">Délai demandé par le serveur (en-tête Retry-After).</param>
public sealed record TransportFailure(TransportFailureKind Kind, int? StatusCode = null, string? Code = null, TimeSpan? RetryAfter = null)
{
    /// <summary>Description courte, sans donnée sensible.</summary>
    /// <returns>Texte lisible.</returns>
    public string Describe() =>
        Kind + (StatusCode is { } status ? $" (HTTP {status})" : string.Empty) + (Code is null ? string.Empty : $" {Code}");
}

/// <summary>Résultat de l'envoi d'une enveloppe de lots.</summary>
/// <param name="Outcomes">Résultat par lot envoyé (un résultat absent vaut « sans résultat »), si la requête a abouti.</param>
/// <param name="Anomalies">Écarts au contrat constatés dans la réponse.</param>
/// <param name="Failure">Échec de la requête entière, le cas échéant.</param>
public sealed record BatchSendResult(IReadOnlyDictionary<BatchId, DeliveryOutcome>? Outcomes, IReadOnlyList<string> Anomalies, TransportFailure? Failure)
{
    /// <summary>Crée un échec de requête.</summary>
    /// <param name="failure">Échec.</param>
    /// <returns>Résultat.</returns>
    public static BatchSendResult Failed(TransportFailure failure) => new(null, [], failure);
}

/// <summary>Résultat d'un échange simple.</summary>
/// <typeparam name="T">Type de la réponse.</typeparam>
/// <param name="Value">Réponse, si l'échange a abouti.</param>
/// <param name="Failure">Échec, le cas échéant.</param>
public sealed record EdgeResponse<T>(T? Value, TransportFailure? Failure)
    where T : class;

/// <summary>Client des opérations agent du serveur local (HTTPS avec certificat client).</summary>
public interface IEdgeAgentClient
{
    /// <summary>Envoie une enveloppe de 1 à 50 lots.</summary>
    /// <param name="batches">Lots, au format du contrat.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat par lot ou échec de la requête.</returns>
    Task<BatchSendResult> SendBatchesAsync(IReadOnlyList<LocalBatchDto> batches, CancellationToken cancellationToken);

    /// <summary>Envoie un signe de vie.</summary>
    /// <param name="heartbeat">Signe de vie.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Accusé de contact, avec la révision de politique attendue.</returns>
    Task<EdgeResponse<ContactDto>> RecordContactAsync(HeartbeatDto heartbeat, CancellationToken cancellationToken);

    /// <summary>Lit la politique de collecte de l'installation.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Politique.</returns>
    Task<EdgeResponse<CollectionPolicyDto>> ReadPolicyAsync(CancellationToken cancellationToken);

    /// <summary>Transmet le résultat de l'application d'une politique.</summary>
    /// <param name="decision">Décision de l'agent (révision ≥ 1).</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Accusé.</returns>
    Task<EdgeResponse<ReceiptDto>> RecordPolicyResultAsync(PolicyDecision decision, CancellationToken cancellationToken);

    /// <summary>Renouvelle le certificat de l'installation avec une nouvelle clé (E2).</summary>
    /// <param name="request">Demande de certificat pour la nouvelle clé.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Nouveau certificat.</returns>
    Task<EdgeResponse<RenewedCertificateDto>> RenewCertificateAsync(RenewalRequestDto request, CancellationToken cancellationToken);
}
