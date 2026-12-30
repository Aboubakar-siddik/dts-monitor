using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Domain.Batches;

/// <summary>Lot local immuable, identifié de façon stable et numéroté pour l'installation.</summary>
public abstract class LocalBatch
{
    /// <summary>Initialise les propriétés communes d'un lot.</summary>
    /// <param name="id">Identifiant stable du lot.</param>
    /// <param name="sequence">Numéro de séquence strictement positif.</param>
    /// <param name="createdAt">Date de création en UTC.</param>
    /// <exception cref="ArgumentException">Identifiant ou date invalides.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Séquence non positive.</exception>
    protected LocalBatch(BatchId id, long sequence, DateTimeOffset createdAt)
    {
        if (!id.IsDefined)
        {
            throw new ArgumentException("L'identifiant du lot doit être défini.", nameof(id));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1L);
        Id = id;
        Sequence = sequence;
        CreatedAt = Observation.EnsureUtc(createdAt, nameof(createdAt));
    }

    /// <summary>Identifiant stable du lot.</summary>
    public BatchId Id { get; }

    /// <summary>Numéro de séquence du lot pour l'installation.</summary>
    public long Sequence { get; }

    /// <summary>Date de création en UTC.</summary>
    public DateTimeOffset CreatedAt { get; }
}
