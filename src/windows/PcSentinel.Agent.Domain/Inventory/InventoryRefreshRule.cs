using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Domain.Inventory;

/// <summary>Dernier relevé d'inventaire placé dans la file d'envoi.</summary>
/// <param name="Fingerprint">Empreinte du relevé.</param>
/// <param name="QueuedAt">Date de mise en file en UTC.</param>
public sealed record InventoryQueueState(string Fingerprint, DateTimeOffset QueuedAt);

/// <summary>Motif de la décision d'envoi d'un relevé d'inventaire.</summary>
public enum InventoryRefreshReason
{
    /// <summary>Aucun relevé n'a encore été mis en file.</summary>
    FirstSnapshot,

    /// <summary>Le contenu a changé depuis le dernier relevé mis en file.</summary>
    Changed,

    /// <summary>L'intervalle d'inventaire de la politique est écoulé.</summary>
    IntervalElapsed,

    /// <summary>L'horloge a reculé depuis le dernier envoi : le relevé est renvoyé par prudence.</summary>
    ClockMovedBack,

    /// <summary>Relevé identique et intervalle non écoulé : pas d'envoi.</summary>
    Unchanged,

    /// <summary>Relevé vide (aucune section lue) : pas d'envoi.</summary>
    Empty,
}

/// <summary>Décide si un relevé d'inventaire doit être mis en file d'envoi.</summary>
public static class InventoryRefreshRule
{
    /// <summary>Évalue un relevé.</summary>
    /// <param name="snapshot">Relevé produit.</param>
    /// <param name="previous">Dernier relevé mis en file, ou <see langword="null"/>.</param>
    /// <param name="inventoryInterval">Intervalle d'inventaire de la politique en vigueur.</param>
    /// <param name="now">Date courante en UTC.</param>
    /// <returns>Motif ; seuls <see cref="InventoryRefreshReason.Unchanged"/> et <see cref="InventoryRefreshReason.Empty"/> excluent l'envoi.</returns>
    public static InventoryRefreshReason Evaluate(InventorySnapshot snapshot, InventoryQueueState? previous, TimeSpan inventoryInterval, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(inventoryInterval, TimeSpan.Zero);
        now = Observation.EnsureUtc(now, nameof(now));

        if (snapshot.Items.Count == 0)
        {
            return InventoryRefreshReason.Empty;
        }

        if (previous is null)
        {
            return InventoryRefreshReason.FirstSnapshot;
        }

        if (!string.Equals(previous.Fingerprint, snapshot.Fingerprint, StringComparison.Ordinal))
        {
            return InventoryRefreshReason.Changed;
        }

        var elapsed = now - previous.QueuedAt;
        if (elapsed < TimeSpan.Zero)
        {
            return InventoryRefreshReason.ClockMovedBack;
        }

        return elapsed >= inventoryInterval ? InventoryRefreshReason.IntervalElapsed : InventoryRefreshReason.Unchanged;
    }

    /// <summary>Indique si un motif entraîne la mise en file.</summary>
    /// <param name="reason">Motif.</param>
    /// <returns><see langword="true"/> si le relevé doit être envoyé.</returns>
    public static bool ShouldQueue(InventoryRefreshReason reason) =>
        reason is not (InventoryRefreshReason.Unchanged or InventoryRefreshReason.Empty);
}
