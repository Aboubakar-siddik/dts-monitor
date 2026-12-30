namespace DtsMonitor.Contracts.Agent;

/// <summary>Signe de vie de l'agent (schéma <c>Heartbeat</c>), distinct des lots historiques.</summary>
public sealed record HeartbeatDto
{
    /// <summary>Date d'émission en UTC.</summary>
    public required DateTimeOffset SentAt { get; init; }

    /// <summary>Version de l'agent.</summary>
    public required string AgentVersion { get; init; }

    /// <summary>Révision de politique appliquée.</summary>
    public required long PolicyRevision { get; init; }

    /// <summary>Nombre de lots en attente dans la file locale.</summary>
    public required int QueueDepth { get; init; }

    /// <summary>Veille ou arrêt annoncés (contrat 0.5.0) ; absent en fonctionnement normal.</summary>
    public PowerEventName? PowerEvent { get; init; }
}

/// <summary>Réponse au signe de vie (schéma <c>Contact</c>).</summary>
public sealed record ContactDto
{
    /// <summary>Date de réception par le serveur en UTC.</summary>
    public required DateTimeOffset ReceivedAt { get; init; }

    /// <summary>Révision de politique attendue par le serveur.</summary>
    public required long PolicyRevision { get; init; }
}

/// <summary>Erreur normalisée (schéma <c>Problem</c>, application/problem+json).</summary>
public sealed record ProblemDto
{
    /// <summary>Type d'erreur (URI).</summary>
    public required string Type { get; init; }

    /// <summary>Titre lisible.</summary>
    public required string Title { get; init; }

    /// <summary>Code HTTP.</summary>
    public required int Status { get; init; }

    /// <summary>Code applicatif stable.</summary>
    public required string Code { get; init; }

    /// <summary>Repère de corrélation.</summary>
    public required Guid TraceId { get; init; }

    /// <summary>Détail sans donnée sensible.</summary>
    public string? Detail { get; init; }
}
