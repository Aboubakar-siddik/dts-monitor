namespace PcSentinel.Contracts.Agent;

/// <summary>Politique de collecte (schéma <c>CollectionPolicy</c>).</summary>
public sealed record CollectionPolicyDto
{
    /// <summary>Révision de la politique.</summary>
    public required long Revision { get; init; }

    /// <summary>Intervalle du signe de vie, de 15 à 3600 secondes.</summary>
    public required int HeartbeatSeconds { get; init; }

    /// <summary>Intervalle des mesures, de 30 à 86 400 secondes.</summary>
    public required int SampleSeconds { get; init; }

    /// <summary>Intervalle de l'inventaire, de 1 à 168 heures.</summary>
    public required int InventoryHours { get; init; }
}

/// <summary>Résultat de l'application d'une politique (schéma <c>ApplicationResult</c>).</summary>
public sealed record ApplicationResultDto
{
    /// <summary>Révision concernée.</summary>
    public required long Revision { get; init; }

    /// <summary>Politique appliquée ou refusée.</summary>
    public required PolicyApplicationStatus Status { get; init; }

    /// <summary>Motif du refus, le cas échéant.</summary>
    public string? Code { get; init; }
}

/// <summary>Accusé d'enregistrement (schéma <c>Receipt</c>).</summary>
public sealed record ReceiptDto
{
    /// <summary>Référence durable de l'enregistrement.</summary>
    public required Guid Id { get; init; }

    /// <summary>Révision logique de la ressource.</summary>
    public required long Revision { get; init; }

    /// <summary>Date d'enregistrement en UTC.</summary>
    public required DateTimeOffset RecordedAt { get; init; }
}
