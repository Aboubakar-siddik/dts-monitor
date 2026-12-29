using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Hosting;
using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Delivery;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Agent.Infrastructure.Collection;
using PcSentinel.Agent.Infrastructure.Identity;
using PcSentinel.Agent.Infrastructure.Inventory;
using PcSentinel.Agent.Infrastructure.Storage;
using PcSentinel.Agent.Infrastructure.Transport;

namespace PcSentinel.Agent.Service;

/// <summary>
/// Assemble les travaux d'une session. Sans installation active : uniquement le travail d'identité (reprise d'une
/// demande d'enrôlement). Avec une installation active : mesures, volumes, inventaire, livraison, signe de vie et
/// identité, tous liés à cette installation (file, état d'inventaire et politique).
/// </summary>
internal sealed class AgentSessionFactory(
    AgentDatabase database,
    IdentityState identity,
    CollectionPolicyHolder policy,
    EnrollmentService enrollment,
    SqliteIdentityStore identityStore,
    CngMachineKeyStore keys,
    IClientCertificateSource certificates,
    TimeProvider timeProvider,
    RecentMeasurements? recent = null) : IAgentSessionFactory
{
    public async Task<AgentSession> CreateAsync(InstallationRecord? installation, CancellationToken cancellationToken)
    {
        if (installation is not { Status: InstallationStatus.Active })
        {
            policy.Reset(CollectionPolicy.LocalDefault);
            var identityOnly = new IdentityJob(enrollment, identity, keys, identityStore, UnavailableEdgeClient.Instance, timeProvider);
            return new AgentSession([identityOnly], installation?.Id ?? Guid.Empty, []);
        }

        var policyStore = new SqlitePolicyStore(database, installation.Id, timeProvider);
        policy.Reset(await policyStore.LoadActiveAsync(cancellationToken).ConfigureAwait(false) ?? CollectionPolicy.LocalDefault);

        var http = AgentHttpClientFactory.Create(installation.Address.Value, new ServerTrustAnchor(installation.Trust.Value, timeProvider), certificates, AgentOptions.Version);
        var client = new EdgeAgentHttpClient(http, timeProvider);
        var outbox = new SqliteBatchOutbox(database, installation.Id, new DpapiContentProtector(), timeProvider);

        var fastCollectors = new MeasurementCollectionRunner(
            [
                new CpuUsageCollector(new WindowsSystemTimesSource()),
                new MemoryCollector(new WindowsMemoryStatusSource()),
                new NetworkThroughputCollector(new WindowsNetworkCounterSource()),
            ],
            timeProvider,
            TimeSpan.FromSeconds(5));
        var volumeCollectors = new MeasurementCollectionRunner([new VolumeCollector(new WindowsVolumeSource())], timeProvider, TimeSpan.FromSeconds(10));
        var inventory = new InventoryCollector(
            [
                new SystemSection(), new BoardSection(), new ProcessorSection(), new MemorySection(), new GraphicsSection(),
                new DiskSection(), new VolumeSection(), new NetworkSection(), new SoftwareSection(),
            ],
            new HostNameSource(),
            timeProvider,
            TimeSpan.FromSeconds(30));

        IScheduledJob Gate(IScheduledJob job) => new ActiveInstallationGate(job, identity);
        var heartbeat = new HeartbeatJob(client, outbox, policy, policyStore, timeProvider, AgentOptions.Version, TimeSpan.FromSeconds(30), identity);

        IScheduledJob[] jobs =
        [
            new IdentityJob(enrollment, identity, keys, identityStore, client, timeProvider),
            Gate(new MeasurementJob("measurements", fastCollectors, outbox, CollectionIntervals.Measurements, TimeSpan.FromSeconds(30), recent)),
            Gate(new MeasurementJob("volumes", volumeCollectors, outbox, CollectionIntervals.Volumes, TimeSpan.FromSeconds(30), recent)),
            Gate(new InventoryJob(inventory, new SqliteInventoryStateStore(database, installation.Id), outbox, policy, timeProvider, TimeSpan.FromMinutes(3))),
            Gate(new DeliveryJob(outbox, client, RetryPolicy.CreateDefault(Random.Shared.NextDouble), timeProvider, TimeSpan.FromMinutes(2), identity)),
            Gate(heartbeat),
        ];

        return new AgentSession(jobs, installation.Id, [http], heartbeat);
    }
}
