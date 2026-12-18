using PcSentinel.Agent.Domain.Inventory;

namespace PcSentinel.Agent.Application.Inventory;

/// <summary>Section de l'inventaire (système, processeur, logiciels…), lue indépendamment des autres.</summary>
public interface IInventorySection
{
    /// <summary>Nom de la section, utilisé dans les diagnostics.</summary>
    string Name { get; }

    /// <summary>Lit les éléments de la section.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Éléments lus ; une donnée inaccessible est omise ou signalée, jamais inventée.</returns>
    IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken);
}

/// <summary>Lecture du nom du poste.</summary>
public interface IHostNameSource
{
    /// <summary>Retourne le nom du poste.</summary>
    /// <returns>Nom du poste, ou <see langword="null"/> s'il est illisible.</returns>
    string? Read();
}
