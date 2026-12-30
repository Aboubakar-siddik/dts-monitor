using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Application.Enrollment;

/// <summary>
/// N'exécute un travail que si une installation active existe : avant l'enrôlement ou après révocation,
/// la collecte et l'envoi sont suspendus sans erreur répétée.
/// </summary>
public sealed class ActiveInstallationGate : IScheduledJob
{
    private readonly IScheduledJob _inner;
    private readonly IdentityState _identity;

    /// <summary>Crée la garde.</summary>
    /// <param name="inner">Travail protégé.</param>
    /// <param name="identity">Installation courante.</param>
    public ActiveInstallationGate(IScheduledJob inner, IdentityState identity)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(identity);
        _inner = inner;
        _identity = identity;
    }

    /// <inheritdoc />
    public string Name => _inner.Name;

    /// <inheritdoc />
    public TimeSpan Timeout => _inner.Timeout;

    /// <inheritdoc />
    public TimeSpan IntervalFor(CollectionPolicy policy) => _inner.IntervalFor(policy);

    /// <inheritdoc />
    public Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken)
    {
        return _identity.Current switch
        {
            null => Task.FromResult(JobRunReport.Ok("Suspendu : agent non enrôlé.")),
            { Status: Domain.Identity.InstallationStatus.Active } => _inner.ExecuteAsync(cancellationToken),
            _ => Task.FromResult(JobRunReport.Ok("Suspendu : installation révoquée, réenrôlement nécessaire.")),
        };
    }
}
