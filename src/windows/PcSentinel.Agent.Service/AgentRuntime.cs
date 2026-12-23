using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Hosting;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Infrastructure.Storage;

namespace PcSentinel.Agent.Service;

/// <summary>Composants du service une fois initialisés, consultés par le canal local.</summary>
/// <param name="Database">Base locale.</param>
/// <param name="IdentityStore">Stockage de l'identité.</param>
/// <param name="Identity">Installation courante.</param>
/// <param name="Policy">Politique en vigueur.</param>
/// <param name="Enrollment">Service d'enrôlement.</param>
/// <param name="Supervisor">Superviseur des travaux.</param>
/// <param name="SelfCheck">Autodiagnostic du démarrage.</param>
/// <param name="Recent">Mesures récentes affichées par l'interface locale.</param>
internal sealed record AgentRuntime(
    AgentDatabase Database,
    SqliteIdentityStore IdentityStore,
    IdentityState Identity,
    CollectionPolicyHolder Policy,
    EnrollmentService Enrollment,
    AgentSupervisor Supervisor,
    IReadOnlyList<SelfCheckItem> SelfCheck,
    RecentMeasurements Recent);

/// <summary>Accès partagé à l'état du service, renseigné au fil du démarrage.</summary>
internal sealed class AgentRuntimeHolder(TimeProvider timeProvider)
{
    private AgentRuntime? _runtime;
    private string? _storageProblem;

    /// <summary>Démarrage du service.</summary>
    public DateTimeOffset StartedAt { get; } = timeProvider.GetUtcNow();

    /// <summary>Composants, une fois initialisés.</summary>
    public AgentRuntime? Runtime
    {
        get => Volatile.Read(ref _runtime);
        set => Volatile.Write(ref _runtime, value);
    }

    /// <summary>Problème de stockage bloquant, le cas échéant.</summary>
    public string? StorageProblem
    {
        get => Volatile.Read(ref _storageProblem);
        set => Volatile.Write(ref _storageProblem, value);
    }
}
