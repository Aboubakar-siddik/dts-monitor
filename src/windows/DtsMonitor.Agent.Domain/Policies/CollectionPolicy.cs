namespace DtsMonitor.Agent.Domain.Policies;

/// <summary>Codes de refus d'une politique, transmis au serveur dans le résultat d'application.</summary>
public static class PolicyRejectionCodes
{
    /// <summary>Un intervalle sort des bornes acceptées par l'agent.</summary>
    public const string IntervalOutOfBounds = "INTERVAL_OUT_OF_BOUNDS";

    /// <summary>Révision antérieure à la politique en vigueur, ou même révision avec un contenu différent.</summary>
    public const string StaleRevision = "STALE_REVISION";

    /// <summary>Révision non strictement positive.</summary>
    public const string InvalidRevision = "INVALID_REVISION";
}

/// <summary>
/// Politique de collecte en vigueur : cadence du signe de vie, des mesures et de l'inventaire.
/// Une politique n'existe que si toutes ses valeurs respectent les bornes du contrat.
/// </summary>
public sealed record CollectionPolicy
{
    /// <summary>Intervalle minimal du signe de vie, en secondes.</summary>
    public const int MinHeartbeatSeconds = 15;

    /// <summary>Intervalle maximal du signe de vie, en secondes.</summary>
    public const int MaxHeartbeatSeconds = 3600;

    /// <summary>Intervalle minimal des mesures, en secondes.</summary>
    public const int MinSampleSeconds = 30;

    /// <summary>Intervalle maximal des mesures, en secondes.</summary>
    public const int MaxSampleSeconds = 86_400;

    /// <summary>Intervalle minimal de l'inventaire, en heures.</summary>
    public const int MinInventoryHours = 1;

    /// <summary>Intervalle maximal de l'inventaire, en heures.</summary>
    public const int MaxInventoryHours = 168;

    private CollectionPolicy(long revision, int heartbeatSeconds, int sampleSeconds, int inventoryHours)
    {
        Revision = revision;
        Heartbeat = TimeSpan.FromSeconds(heartbeatSeconds);
        Sample = TimeSpan.FromSeconds(sampleSeconds);
        Inventory = TimeSpan.FromHours(inventoryHours);
    }

    /// <summary>
    /// Politique locale appliquée tant qu'aucune politique n'a été reçue du serveur :
    /// signe de vie toutes les 30 s, mesures toutes les 60 s, inventaire toutes les 24 h. Révision 0.
    /// </summary>
    public static CollectionPolicy LocalDefault { get; } = new(0, 30, 60, 24);

    /// <summary>Révision : 0 pour la politique locale, au moins 1 pour une politique du serveur.</summary>
    public long Revision { get; }

    /// <summary>Intervalle du signe de vie.</summary>
    public TimeSpan Heartbeat { get; }

    /// <summary>Intervalle des mesures.</summary>
    public TimeSpan Sample { get; }

    /// <summary>Intervalle maximal entre deux envois d'inventaire sans changement.</summary>
    public TimeSpan Inventory { get; }

    /// <summary>Indique s'il s'agit de la politique locale par défaut.</summary>
    public bool IsLocalDefault => Revision == 0;

    /// <summary>
    /// Évalue une politique reçue par rapport à la politique en vigueur. La politique en vigueur est conservée
    /// si la nouvelle est refusée. Une même révision au contenu identique est acceptée sans changement.
    /// </summary>
    /// <param name="revision">Révision reçue.</param>
    /// <param name="heartbeatSeconds">Intervalle du signe de vie, en secondes.</param>
    /// <param name="sampleSeconds">Intervalle des mesures, en secondes.</param>
    /// <param name="inventoryHours">Intervalle de l'inventaire, en heures.</param>
    /// <returns>Décision et politique en vigueur après évaluation.</returns>
    public PolicyDecision Evaluate(long revision, int heartbeatSeconds, int sampleSeconds, int inventoryHours)
    {
        if (revision < 1)
        {
            return PolicyDecision.Reject(revision, PolicyRejectionCodes.InvalidRevision, this);
        }

        if (!InRange(heartbeatSeconds, MinHeartbeatSeconds, MaxHeartbeatSeconds)
            || !InRange(sampleSeconds, MinSampleSeconds, MaxSampleSeconds)
            || !InRange(inventoryHours, MinInventoryHours, MaxInventoryHours))
        {
            return PolicyDecision.Reject(revision, PolicyRejectionCodes.IntervalOutOfBounds, this);
        }

        var candidate = new CollectionPolicy(revision, heartbeatSeconds, sampleSeconds, inventoryHours);
        if (revision < Revision || (revision == Revision && candidate != this))
        {
            return PolicyDecision.Reject(revision, PolicyRejectionCodes.StaleRevision, this);
        }

        return PolicyDecision.Apply(revision == Revision ? this : candidate, changed: revision != Revision);
    }

    private static bool InRange(int value, int minimum, int maximum) => value >= minimum && value <= maximum;
}

/// <summary>Résultat de l'évaluation d'une politique reçue.</summary>
public sealed record PolicyDecision
{
    private PolicyDecision(long revision, bool applied, bool changed, string? rejectionCode, CollectionPolicy effective)
    {
        Revision = revision;
        Applied = applied;
        Changed = changed;
        RejectionCode = rejectionCode;
        Effective = effective;
    }

    /// <summary>Révision reçue.</summary>
    public long Revision { get; }

    /// <summary>Indique si la politique reçue est en vigueur.</summary>
    public bool Applied { get; }

    /// <summary>Indique si la politique en vigueur a changé.</summary>
    public bool Changed { get; }

    /// <summary>Code de refus (<see cref="PolicyRejectionCodes"/>), ou <see langword="null"/> si appliquée.</summary>
    public string? RejectionCode { get; }

    /// <summary>Politique en vigueur après la décision.</summary>
    public CollectionPolicy Effective { get; }

    internal static PolicyDecision Apply(CollectionPolicy policy, bool changed) =>
        new(policy.Revision, applied: true, changed, rejectionCode: null, policy);

    internal static PolicyDecision Reject(long revision, string code, CollectionPolicy current) =>
        new(revision, applied: false, changed: false, code, current);
}
