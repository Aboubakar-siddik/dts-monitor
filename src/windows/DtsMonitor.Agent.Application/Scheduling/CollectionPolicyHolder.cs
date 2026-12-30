using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Application.Scheduling;

/// <summary>
/// Détient la politique de collecte en vigueur, partagée par le planificateur et les travaux.
/// Toute politique refusée laisse la précédente en vigueur. Sûr en accès concurrent.
/// </summary>
public sealed class CollectionPolicyHolder
{
    private readonly Lock _gate = new();
    private CollectionPolicy _current;

    /// <summary>Crée le détenteur.</summary>
    /// <param name="initial">Politique initiale : dernière politique valide enregistrée, ou politique locale par défaut.</param>
    public CollectionPolicyHolder(CollectionPolicy? initial = null)
    {
        _current = initial ?? CollectionPolicy.LocalDefault;
    }

    /// <summary>Déclenché après chaque changement de politique, hors verrou.</summary>
    public event EventHandler<CollectionPolicy>? Changed;

    /// <summary>Politique en vigueur.</summary>
    public CollectionPolicy Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Remplace la politique sans comparaison de révision : uniquement pour la politique initiale d'une nouvelle
    /// installation (enrôlement ou réenrôlement), dont les révisions repartent de zéro.
    /// </summary>
    /// <param name="policy">Politique initiale.</param>
    public void Reset(CollectionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        bool changed;
        lock (_gate)
        {
            changed = _current != policy;
            _current = policy;
        }

        if (changed)
        {
            Changed?.Invoke(this, policy);
        }
    }

    /// <summary>Évalue et, si elle est valide et plus récente, applique une politique reçue.</summary>
    /// <param name="revision">Révision.</param>
    /// <param name="heartbeatSeconds">Intervalle du signe de vie, en secondes.</param>
    /// <param name="sampleSeconds">Intervalle des mesures, en secondes.</param>
    /// <param name="inventoryHours">Intervalle de l'inventaire, en heures.</param>
    /// <returns>Décision, à renvoyer au serveur.</returns>
    public PolicyDecision Apply(long revision, int heartbeatSeconds, int sampleSeconds, int inventoryHours)
    {
        PolicyDecision decision;
        lock (_gate)
        {
            decision = _current.Evaluate(revision, heartbeatSeconds, sampleSeconds, inventoryHours);
            _current = decision.Effective;
        }

        if (decision.Changed)
        {
            Changed?.Invoke(this, decision.Effective);
        }

        return decision;
    }
}
