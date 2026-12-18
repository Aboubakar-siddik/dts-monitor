using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Domain.Batches;

/// <summary>Lot immuable d'observations, écrit sur disque avant toute tentative d'envoi.</summary>
public sealed class MeasurementBatch
{
    /// <summary>Nombre maximal d'observations par lot (contrat d'échange).</summary>
    public const int MaxObservations = 500;

    /// <summary>Crée un lot d'observations.</summary>
    /// <param name="id">Identifiant stable du lot.</param>
    /// <param name="sequence">Numéro de séquence strictement positif, propre à l'installation.</param>
    /// <param name="createdAt">Date de création du lot en UTC.</param>
    /// <param name="observations">Entre 1 et <see cref="MaxObservations"/> observations.</param>
    /// <exception cref="ArgumentException">Identifiant, date ou contenu invalides.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Séquence non positive.</exception>
    public MeasurementBatch(BatchId id, long sequence, DateTimeOffset createdAt, IEnumerable<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        if (!id.IsDefined)
        {
            throw new ArgumentException("L'identifiant du lot doit être défini.", nameof(id));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1L);
        var items = observations.ToArray();
        if (items.Length is 0 or > MaxObservations)
        {
            throw new ArgumentException($"Un lot contient entre 1 et {MaxObservations} observations.", nameof(observations));
        }

        if (items.Any(item => item is null))
        {
            throw new ArgumentException("Un lot ne peut pas contenir d'observation nulle.", nameof(observations));
        }

        Id = id;
        Sequence = sequence;
        CreatedAt = Observation.EnsureUtc(createdAt, nameof(createdAt));
        Observations = items;
    }

    /// <summary>Identifiant stable du lot.</summary>
    public BatchId Id { get; }

    /// <summary>Numéro de séquence du lot pour l'installation.</summary>
    public long Sequence { get; }

    /// <summary>Date de création en UTC.</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>Observations du lot, dans leur ordre de collecte.</summary>
    public IReadOnlyList<Observation> Observations { get; }
}
