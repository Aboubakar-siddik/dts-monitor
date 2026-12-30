using DtsMonitor.Agent.Domain.Delivery;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Application.Outbox;

/// <summary>Lot prêt à être envoyé : suivi de livraison et contenu au format du contrat, identiques à chaque renvoi.</summary>
/// <param name="Delivery">Suivi de livraison.</param>
/// <param name="Content">Contenu du lot.</param>
public sealed record OutboxEntry(BatchDelivery Delivery, LocalBatchDto Content);

/// <summary>Lots à envoyer et lots écartés car illisibles.</summary>
/// <param name="Entries">Lots prêts, par séquence croissante.</param>
/// <param name="UnreadableCount">Lots isolés lors de cette lecture (contenu altéré ou indéchiffrable).</param>
public sealed record OutboxReadResult(IReadOnlyList<OutboxEntry> Entries, int UnreadableCount);

/// <summary>Côté livraison de la boîte d'envoi durable.</summary>
public interface IDeliveryOutbox
{
    /// <summary>Lit les lots en attente dont l'échéance de renvoi est atteinte, par séquence croissante.</summary>
    /// <param name="maxBatches">Nombre maximal de lots.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Lots prêts et nombre de lots isolés.</returns>
    Task<OutboxReadResult> ReadDueAsync(int maxBatches, CancellationToken cancellationToken);

    /// <summary>Enregistre les résultats : retrait après confirmation uniquement, isolement des refus, renvoi différé sinon.</summary>
    /// <param name="deliveries">Suivis mis à jour.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    Task SaveOutcomesAsync(IReadOnlyCollection<BatchDelivery> deliveries, CancellationToken cancellationToken);

    /// <summary>Nombre de lots en attente d'envoi (profondeur de file annoncée au serveur).</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Nombre de lots en attente.</returns>
    Task<int> CountPendingAsync(CancellationToken cancellationToken);
}
