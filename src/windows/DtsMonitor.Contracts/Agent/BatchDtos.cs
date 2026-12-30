using System.Text.Json.Serialization;

namespace DtsMonitor.Contracts.Agent;

/// <summary>Enveloppe d'envoi de lots (schéma <c>BatchRequest</c>).</summary>
public sealed record BatchRequestDto
{
    /// <summary>Nombre maximal de lots par enveloppe.</summary>
    public const int MaxBatches = 50;

    /// <summary>Lots envoyés, de 1 à <see cref="MaxBatches"/>.</summary>
    public required IReadOnlyList<LocalBatchDto> Batches { get; init; }
}

/// <summary>Lot local (schéma <c>LocalBatch</c>).</summary>
public sealed record LocalBatchDto
{
    /// <summary>Version courante du format des lots.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Identifiant stable du lot.</summary>
    public required Guid Id { get; init; }

    /// <summary>Séquence du lot, transmise sous forme de chaîne décimale.</summary>
    [JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
    public required long Sequence { get; init; }

    /// <summary>Version du format du lot.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Contenu : mesures ou inventaire.</summary>
    public required LocalBatchPayloadDto Payload { get; init; }
}

/// <summary>Contenu d'un lot, distingué par la propriété <c>kind</c>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(MeasurementsPayloadDto), "measurements")]
[JsonDerivedType(typeof(InventoryPayloadDto), "inventory")]
public abstract record LocalBatchPayloadDto;

/// <summary>Contenu « mesures » (schéma <c>Measurements</c>).</summary>
public sealed record MeasurementsPayloadDto : LocalBatchPayloadDto
{
    /// <summary>Observations, de 1 à 500.</summary>
    public required IReadOnlyList<ObservationDto> Observations { get; init; }
}

/// <summary>Contenu « inventaire » (schéma <c>InventoryPayload</c>).</summary>
public sealed record InventoryPayloadDto : LocalBatchPayloadDto
{
    /// <summary>Instantané d'inventaire.</summary>
    public required InventorySnapshotDto Snapshot { get; init; }
}

/// <summary>
/// Observation (schémas <c>Reading</c> et <c>Unavailable</c>) : la valeur n'est sérialisée que pour la qualité « valid ».
/// </summary>
public sealed record ObservationDto
{
    /// <summary>Indicateur.</summary>
    public required MetricName Metric { get; init; }

    /// <summary>Repère du composant.</summary>
    public required string Component { get; init; }

    /// <summary>Date de mesure en UTC.</summary>
    public required DateTimeOffset MeasuredAt { get; init; }

    /// <summary>Unité.</summary>
    public required UnitName Unit { get; init; }

    /// <summary>Qualité.</summary>
    public required QualityName Quality { get; init; }

    /// <summary>Valeur, uniquement pour une mesure valide.</summary>
    public double? Value { get; init; }
}

/// <summary>Instantané d'inventaire (schéma <c>Inventory</c>).</summary>
public sealed record InventorySnapshotDto
{
    /// <summary>Date du relevé en UTC.</summary>
    public required DateTimeOffset ObservedAt { get; init; }

    /// <summary>Couverture du relevé.</summary>
    public required InventoryCoverage Coverage { get; init; }

    /// <summary>Nom d'hôte du poste (contrat 0.3.0).</summary>
    public string? HostName { get; init; }

    /// <summary>Éléments relevés, au plus 2000.</summary>
    public required IReadOnlyList<InventoryItemDto> Items { get; init; }
}

/// <summary>Élément d'inventaire (schéma <c>InventoryItem</c>).</summary>
public sealed record InventoryItemDto
{
    /// <summary>Catégorie.</summary>
    public required InventoryItemKind Kind { get; init; }

    /// <summary>Libellé.</summary>
    public required string Label { get; init; }

    /// <summary>Fabricant ou éditeur.</summary>
    public string? Manufacturer { get; init; }

    /// <summary>Version.</summary>
    public string? Version { get; init; }

    /// <summary>Numéro de série, s'il est lisible.</summary>
    public string? Serial { get; init; }

    /// <summary>Capacité en octets, transmise sous forme de chaîne décimale.</summary>
    [JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
    public long? CapacityBytes { get; init; }

    /// <summary>Adresse matérielle d'une interface réseau.</summary>
    public string? Mac { get; init; }

    /// <summary>Adresses IP d'une interface réseau.</summary>
    public IReadOnlyList<string>? Addresses { get; init; }

    /// <summary>État de santé déclaré.</summary>
    public InventoryHealth? Health { get; init; }

    /// <summary>Attributs complémentaires, au plus 20 (contrat 0.3.0).</summary>
    public IReadOnlyDictionary<string, string>? Attributes { get; init; }
}

/// <summary>Résultats d'un envoi de lots (schéma <c>BatchResult</c>).</summary>
public sealed record BatchResultDto
{
    /// <summary>Date de réception par le serveur en UTC.</summary>
    public required DateTimeOffset ReceivedAt { get; init; }

    /// <summary>Un résultat par lot traité.</summary>
    public required IReadOnlyList<DeliveryResultDto> Results { get; init; }
}

/// <summary>Résultat pour un lot (schéma <c>DeliveryResult</c>).</summary>
public sealed record DeliveryResultDto
{
    /// <summary>Identifiant du lot.</summary>
    public required Guid Id { get; init; }

    /// <summary>Résultat.</summary>
    public required DeliveryStatus Status { get; init; }

    /// <summary>Code explicatif.</summary>
    public string? Code { get; init; }

    /// <summary>Délai minimal avant nouvel envoi, en secondes.</summary>
    public int? RetryAfterSeconds { get; init; }
}
