using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>Contexte d'une collecte : date de mesure et horloge monotone pour le calcul des durées.</summary>
/// <param name="MeasuredAt">Date de mesure en UTC.</param>
/// <param name="Timestamp">Horodatage monotone (non affecté par les changements d'heure).</param>
/// <param name="TimestampFrequency">Nombre d'unités d'horodatage par seconde.</param>
public readonly record struct CollectionContext(DateTimeOffset MeasuredAt, long Timestamp, long TimestampFrequency);

/// <summary>Collecteur d'un groupe d'indicateurs.</summary>
public interface IMeasurementCollector
{
    /// <summary>Nom du collecteur, utilisé dans les diagnostics.</summary>
    string Name { get; }

    /// <summary>Réalise une collecte.</summary>
    /// <param name="context">Contexte de la collecte.</param>
    /// <returns>Observations produites, valides ou indisponibles.</returns>
    IReadOnlyList<Observation> Collect(CollectionContext context);
}
