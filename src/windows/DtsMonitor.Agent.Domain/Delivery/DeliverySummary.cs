namespace DtsMonitor.Agent.Domain.Delivery;

/// <summary>État global de la file locale, affiché par l'interface et transmis dans le signe de vie.</summary>
public enum DeliveryHealth
{
    /// <summary>Aucun lot en attente.</summary>
    UpToDate,

    /// <summary>Des lots attendent leur envoi ou leur confirmation.</summary>
    Pending,

    /// <summary>L'espace réservé à la file atteint le seuil d'alerte.</summary>
    QuotaThreatened,

    /// <summary>L'espace réservé est plein : de nouvelles mesures ne peuvent plus être conservées.</summary>
    StorageFull,
}

/// <summary>Synthèse de la file de livraison locale.</summary>
public sealed class DeliverySummary
{
    /// <summary>Part de l'espace réservé à partir de laquelle une alerte est levée.</summary>
    public const double QuotaWarningRatio = 0.8;

    /// <summary>Crée une synthèse de la file locale.</summary>
    /// <param name="pendingCount">Nombre de lots en attente.</param>
    /// <param name="quarantinedCount">Nombre de lots isolés (refusés ou en conflit).</param>
    /// <param name="oldestPendingAt">Date de mise en file du plus ancien lot en attente.</param>
    /// <param name="lastConfirmedAt">Date de la dernière confirmation reçue.</param>
    /// <param name="storageBytesUsed">Espace occupé par la file, en octets.</param>
    /// <param name="storageQuotaBytes">Espace réservé à la file, en octets.</param>
    public DeliverySummary(int pendingCount, int quarantinedCount, DateTimeOffset? oldestPendingAt, DateTimeOffset? lastConfirmedAt, long storageBytesUsed, long storageQuotaBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pendingCount);
        ArgumentOutOfRangeException.ThrowIfNegative(quarantinedCount);
        ArgumentOutOfRangeException.ThrowIfNegative(storageBytesUsed);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(storageQuotaBytes);
        if ((pendingCount == 0) != (oldestPendingAt is null))
        {
            throw new ArgumentException("La date du plus ancien lot n'est renseignée que s'il existe des lots en attente.", nameof(oldestPendingAt));
        }

        PendingCount = pendingCount;
        QuarantinedCount = quarantinedCount;
        OldestPendingAt = oldestPendingAt;
        LastConfirmedAt = lastConfirmedAt;
        StorageBytesUsed = storageBytesUsed;
        StorageQuotaBytes = storageQuotaBytes;
    }

    /// <summary>Nombre de lots en attente.</summary>
    public int PendingCount { get; }

    /// <summary>Nombre de lots isolés.</summary>
    public int QuarantinedCount { get; }

    /// <summary>Date de mise en file du plus ancien lot en attente.</summary>
    public DateTimeOffset? OldestPendingAt { get; }

    /// <summary>Date de la dernière confirmation reçue du serveur.</summary>
    public DateTimeOffset? LastConfirmedAt { get; }

    /// <summary>Espace occupé par la file.</summary>
    public long StorageBytesUsed { get; }

    /// <summary>Espace réservé à la file.</summary>
    public long StorageQuotaBytes { get; }

    /// <summary>État global de la file, l'espace disque étant prioritaire sur le nombre de lots.</summary>
    public DeliveryHealth Health =>
        StorageBytesUsed >= StorageQuotaBytes ? DeliveryHealth.StorageFull
        : StorageBytesUsed >= StorageQuotaBytes * QuotaWarningRatio ? DeliveryHealth.QuotaThreatened
        : PendingCount > 0 ? DeliveryHealth.Pending
        : DeliveryHealth.UpToDate;

    /// <summary>Ancienneté du plus ancien lot en attente.</summary>
    /// <param name="now">Instant courant en UTC.</param>
    /// <returns>Ancienneté, ou <see langword="null"/> si aucun lot n'est en attente.</returns>
    public TimeSpan? OldestPendingAge(DateTimeOffset now) =>
        OldestPendingAt is { } oldest ? (now > oldest ? now - oldest : TimeSpan.Zero) : null;
}
