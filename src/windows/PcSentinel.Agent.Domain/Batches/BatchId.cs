using System.Globalization;

namespace PcSentinel.Agent.Domain.Batches;

/// <summary>
/// Identifiant stable d'un lot local. Il est conservé à l'identique lors de chaque renvoi,
/// ce qui permet au serveur de dédupliquer.
/// </summary>
public readonly record struct BatchId
{
    /// <summary>Crée un identifiant à partir d'un UUID non vide.</summary>
    /// <param name="value">UUID du lot.</param>
    /// <exception cref="ArgumentException">UUID vide.</exception>
    public BatchId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("L'identifiant d'un lot ne peut pas être vide.", nameof(value));
        }

        Value = value;
    }

    /// <summary>UUID du lot.</summary>
    public Guid Value { get; }

    /// <summary>Indique si l'identifiant a été initialisé (une valeur par défaut est invalide).</summary>
    public bool IsDefined => Value != Guid.Empty;

    /// <summary>Crée un nouvel identifiant ordonné dans le temps (UUID version 7).</summary>
    /// <returns>Nouvel identifiant.</returns>
    public static BatchId New() => new(Guid.CreateVersion7());

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}
