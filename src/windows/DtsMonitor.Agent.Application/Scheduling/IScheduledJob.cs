using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Application.Scheduling;

/// <summary>Compte rendu d'une exécution de travail.</summary>
/// <param name="Summary">Résumé lisible, sans donnée sensible.</param>
/// <param name="Warnings">Anomalies partielles (collecteur en échec, section non lue...).</param>
public sealed record JobRunReport(string Summary, IReadOnlyList<string> Warnings)
{
    /// <summary>Crée un compte rendu sans anomalie.</summary>
    /// <param name="summary">Résumé.</param>
    /// <returns>Compte rendu.</returns>
    public static JobRunReport Ok(string summary) => new(summary, []);
}

/// <summary>Travail périodique exécuté par le planificateur.</summary>
public interface IScheduledJob
{
    /// <summary>Nom unique du travail (diagnostics et étalement du démarrage).</summary>
    string Name { get; }

    /// <summary>Durée maximale d'une exécution ; au-delà, l'annulation est demandée.</summary>
    TimeSpan Timeout { get; }

    /// <summary>Intervalle du travail pour une politique donnée.</summary>
    /// <param name="policy">Politique en vigueur.</param>
    /// <returns>Intervalle strictement positif.</returns>
    TimeSpan IntervalFor(CollectionPolicy policy);

    /// <summary>Exécute le travail une fois.</summary>
    /// <param name="cancellationToken">Annulé à l'arrêt du service ou au dépassement de <see cref="Timeout"/>.</param>
    /// <returns>Compte rendu.</returns>
    Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken);
}
