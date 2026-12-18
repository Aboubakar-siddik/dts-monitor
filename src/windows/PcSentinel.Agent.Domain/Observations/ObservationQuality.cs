namespace PcSentinel.Agent.Domain.Observations;

/// <summary>
/// Qualité d'une observation. Seule une observation <see cref="Valid"/> porte une valeur numérique :
/// une donnée indisponible n'est jamais représentée par zéro.
/// </summary>
public enum ObservationQuality
{
    /// <summary>Valeur mesurée et exploitable.</summary>
    Valid,

    /// <summary>Le matériel ou le système ne fournit pas cette mesure.</summary>
    Unsupported,

    /// <summary>L'accès à la mesure a été refusé au compte du service.</summary>
    Denied,

    /// <summary>La lecture a échoué.</summary>
    Error,

    /// <summary>La collecte est désactivée par la politique.</summary>
    Disabled,

    /// <summary>La source n'a pas fourni de valeur récente.</summary>
    Stale,

    /// <summary>Mesure en préparation : un second échantillon est nécessaire (démarrage, sortie de veille).</summary>
    Warming,
}
