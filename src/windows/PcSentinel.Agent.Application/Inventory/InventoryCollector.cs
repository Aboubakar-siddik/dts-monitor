using PcSentinel.Agent.Domain.Inventory;

namespace PcSentinel.Agent.Application.Inventory;

/// <summary>Résultat de la lecture d'une section.</summary>
/// <param name="Section">Nom de la section.</param>
/// <param name="ItemCount">Nombre d'éléments retenus.</param>
/// <param name="Failure">Raison de l'échec, ou <see langword="null"/> si la section a été lue.</param>
public sealed record InventorySectionResult(string Section, int ItemCount, string? Failure);

/// <summary>Relevé produit et détail par section.</summary>
/// <param name="Snapshot">Relevé d'inventaire.</param>
/// <param name="Sections">Résultat de chaque section.</param>
public sealed record InventoryCollectionResult(InventorySnapshot Snapshot, IReadOnlyList<InventorySectionResult> Sections);

/// <summary>
/// Produit un relevé d'inventaire en lisant chaque section de façon isolée et dans un budget de temps.
/// Le relevé n'est déclaré complet que si toutes les sections ont été lues et qu'aucun élément n'a été écarté
/// pour dépassement de la limite du contrat.
/// </summary>
public sealed class InventoryCollector
{
    private readonly IInventorySection[] _sections;
    private readonly IHostNameSource _hostName;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _sectionBudget;

    /// <summary>Crée le collecteur.</summary>
    /// <param name="sections">Sections, de noms distincts.</param>
    /// <param name="hostName">Source du nom du poste.</param>
    /// <param name="timeProvider">Horloge.</param>
    /// <param name="sectionBudget">Durée maximale par section.</param>
    public InventoryCollector(IEnumerable<IInventorySection> sections, IHostNameSource hostName, TimeProvider timeProvider, TimeSpan sectionBudget)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(hostName);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sectionBudget, TimeSpan.Zero);
        _sections = sections.ToArray();
        if (_sections.Select(section => section.Name).Distinct(StringComparer.Ordinal).Count() != _sections.Length)
        {
            throw new ArgumentException("Chaque section doit avoir un nom unique.", nameof(sections));
        }

        _hostName = hostName;
        _timeProvider = timeProvider;
        _sectionBudget = sectionBudget;
    }

    /// <summary>Réalise un relevé d'inventaire.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Relevé et résultats par section.</returns>
    public async Task<InventoryCollectionResult> CollectAsync(CancellationToken cancellationToken)
    {
        var observedAt = _timeProvider.GetUtcNow().ToUniversalTime();
        var items = new List<InventoryItem>();
        var results = new List<InventorySectionResult>();
        var complete = true;

        var executions = _sections
            .Select(section => (Section: section, Task: Task.Run(() => section.Read(cancellationToken), CancellationToken.None)))
            .ToArray();

        foreach (var (section, task) in executions)
        {
            try
            {
                var sectionItems = await task.WaitAsync(_sectionBudget, _timeProvider, cancellationToken).ConfigureAwait(false);
                var valid = sectionItems.Where(item => item is not null).ToArray();
                var room = InventorySnapshot.MaxItems - items.Count;
                if (valid.Length > room)
                {
                    complete = false;
                    items.AddRange(valid.Take(room));
                    results.Add(new InventorySectionResult(section.Name, room, $"{valid.Length - room} élément(s) écarté(s) : limite de {InventorySnapshot.MaxItems} atteinte."));
                }
                else
                {
                    items.AddRange(valid);
                    results.Add(new InventorySectionResult(section.Name, valid.Length, null));
                }
            }
            catch (TimeoutException)
            {
                complete = false;
                results.Add(new InventorySectionResult(section.Name, 0, $"Budget de {_sectionBudget.TotalSeconds:0.###} s dépassé."));
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
            {
                complete = false;
                var reason = exception is UnauthorizedAccessException ? "Accès refusé." : $"Échec : {exception.GetType().Name}.";
                results.Add(new InventorySectionResult(section.Name, 0, reason));
            }
        }

        string? hostName;
        try
        {
            hostName = _hostName.Read();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            hostName = null;
            complete = false;
            results.Add(new InventorySectionResult("hostname", 0, $"Échec : {exception.GetType().Name}."));
        }

        var snapshot = new InventorySnapshot(observedAt, complete ? InventoryCoverage.Complete : InventoryCoverage.Partial, hostName, items);
        return new InventoryCollectionResult(snapshot, results);
    }
}
