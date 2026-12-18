using PcSentinel.Agent.Domain.Batches;

namespace PcSentinel.Agent.Application.Outbox;

/// <summary>
/// Boîte d'envoi durable des lots (file SQLite en tâche 4.6).
/// </summary>
public interface IBatchOutbox
{
    /// <summary>
    /// Écrit des lots de façon atomique (tout ou rien) avant toute tentative d'envoi. La file attribue à chaque lot
    /// un identifiant stable et un numéro de séquence strictement croissant, sans trou ni doublon.
    /// </summary>
    /// <param name="drafts">Brouillons, dans l'ordre souhaité des séquences.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Lots écrits, dans le même ordre.</returns>
    Task<IReadOnlyList<LocalBatch>> EnqueueAsync(IReadOnlyList<BatchDraft> drafts, CancellationToken cancellationToken);
}
