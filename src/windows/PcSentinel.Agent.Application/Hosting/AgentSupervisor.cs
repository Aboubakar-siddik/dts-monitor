using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Identity;

namespace PcSentinel.Agent.Application.Hosting;

/// <summary>Travaux d'une session, liés à une installation donnée (ou à l'absence d'installation).</summary>
/// <param name="Jobs">Travaux à planifier (au moins un).</param>
/// <param name="StaggerSeed">Graine d'étalement : identifiant de l'installation.</param>
/// <param name="Resources">Ressources libérées en fin de session (clients HTTPS, certificats).</param>
public sealed record AgentSession(IReadOnlyList<IScheduledJob> Jobs, Guid StaggerSeed, IReadOnlyList<IDisposable> Resources);

/// <summary>Construit les travaux correspondant à l'installation courante.</summary>
public interface IAgentSessionFactory
{
    /// <summary>Construit une session.</summary>
    /// <param name="installation">Installation courante, ou <see langword="null"/> avant enrôlement.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Session prête à être planifiée.</returns>
    Task<AgentSession> CreateAsync(InstallationRecord? installation, CancellationToken cancellationToken);
}

/// <summary>
/// Supervise l'agent : planifie les travaux de l'installation courante et reconstruit la session lorsque
/// l'installation change (enrôlement, réenrôlement, révocation). Un renouvellement de certificat ne redémarre pas
/// la session : le certificat client suit automatiquement l'installation.
/// </summary>
public sealed class AgentSupervisor
{
    private readonly IdentityState _identity;
    private readonly CollectionPolicyHolder _policy;
    private readonly IAgentSessionFactory _factory;
    private readonly TimeProvider _timeProvider;
    private JobScheduler? _current;
    private int _sessions;

    /// <summary>Crée le superviseur.</summary>
    /// <param name="identity">Installation courante.</param>
    /// <param name="policy">Politique en vigueur.</param>
    /// <param name="factory">Fabrique des sessions.</param>
    /// <param name="timeProvider">Horloge.</param>
    public AgentSupervisor(IdentityState identity, CollectionPolicyHolder policy, IAgentSessionFactory factory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _identity = identity;
        _policy = policy;
        _factory = factory;
        _timeProvider = timeProvider;
    }

    /// <summary>Planificateur de la session en cours, pour les diagnostics.</summary>
    public JobScheduler? CurrentScheduler => Volatile.Read(ref _current);

    /// <summary>Nombre de sessions démarrées depuis le lancement.</summary>
    public int SessionsStarted => Volatile.Read(ref _sessions);

    /// <summary>Exécute les sessions successives jusqu'à l'arrêt du service.</summary>
    /// <param name="stoppingToken">Arrêt du service.</param>
    /// <returns>Tâche de fond.</returns>
    public async Task RunAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var installation = _identity.Current;
            var session = await _factory.CreateAsync(installation, stoppingToken).ConfigureAwait(false);
            using var sessionEnd = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

            void OnIdentityChanged(object? sender, EventArgs e)
            {
                if (!IsSameSession(installation, _identity.Current))
                {
                    sessionEnd.Cancel();
                }
            }

            _identity.Changed += OnIdentityChanged;
            using var scheduler = new JobScheduler(session.Jobs, _policy, _timeProvider, session.StaggerSeed);
            try
            {
                Volatile.Write(ref _current, scheduler);
                Interlocked.Increment(ref _sessions);
                OnIdentityChanged(this, EventArgs.Empty);
                await scheduler.RunAsync(sessionEnd.Token).ConfigureAwait(false);
            }
            finally
            {
                _identity.Changed -= OnIdentityChanged;
                Volatile.Write(ref _current, null);
                foreach (var resource in session.Resources)
                {
                    resource.Dispose();
                }
            }
        }
    }

    private static bool IsSameSession(InstallationRecord? started, InstallationRecord? current) =>
        started?.Id == current?.Id && started?.Status == current?.Status;
}
