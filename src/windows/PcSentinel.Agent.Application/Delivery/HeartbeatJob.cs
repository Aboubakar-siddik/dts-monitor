using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Outbox;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Application.Delivery;

/// <summary>
/// Signe de vie, indépendant de l'envoi des lots. La réponse indique la révision de politique attendue :
/// si elle est plus récente, la politique est lue, évaluée, enregistrée si elle est appliquée, et le résultat
/// (appliquée ou refusée avec son motif) est transmis au serveur.
/// </summary>
public sealed class HeartbeatJob : IScheduledJob
{
    /// <summary>Nom du travail.</summary>
    public const string JobName = "heartbeat";

    private readonly IEdgeAgentClient _client;
    private readonly IDeliveryOutbox _outbox;
    private readonly CollectionPolicyHolder _policy;
    private readonly IPolicyStore _policyStore;
    private readonly TimeProvider _timeProvider;
    private readonly string _agentVersion;
    private readonly IdentityState? _identity;
    private long _lastRejectedRevision;

    /// <summary>Crée le travail.</summary>
    /// <param name="client">Client du serveur local.</param>
    /// <param name="outbox">Boîte d'envoi (profondeur de file).</param>
    /// <param name="policy">Politique en vigueur.</param>
    /// <param name="policyStore">Conservation de la politique appliquée.</param>
    /// <param name="timeProvider">Horloge.</param>
    /// <param name="agentVersion">Version de l'agent (1 à 30 caractères).</param>
    /// <param name="timeout">Durée maximale d'une exécution.</param>
    /// <param name="identity">Installation courante, informée d'une révocation (<c>AGENT_REVOKED</c>).</param>
    public HeartbeatJob(IEdgeAgentClient client, IDeliveryOutbox outbox, CollectionPolicyHolder policy, IPolicyStore policyStore, TimeProvider timeProvider, string agentVersion, TimeSpan timeout, IdentityState? identity = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(policyStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(agentVersion);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(agentVersion.Length, 30, nameof(agentVersion));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        _client = client;
        _outbox = outbox;
        _policy = policy;
        _policyStore = policyStore;
        _timeProvider = timeProvider;
        _agentVersion = agentVersion;
        Timeout = timeout;
        _identity = identity;
    }

    /// <inheritdoc />
    public string Name => JobName;

    /// <inheritdoc />
    public TimeSpan Timeout { get; }

    /// <inheritdoc />
    public TimeSpan IntervalFor(CollectionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return policy.Heartbeat;
    }

    /// <summary>
    /// Envoie immédiatement un dernier signe de vie annonçant la veille ou l'arrêt du poste (ADR 0014, P2), hors
    /// planification et sans lecture de politique. Rien n'est envoyé avant l'enrôlement ou après une révocation.
    /// </summary>
    /// <param name="powerEvent">Événement annoncé.</param>
    /// <param name="cancellationToken">Annulation (délai très court imposé par Windows).</param>
    /// <returns><see langword="true"/> si le serveur a confirmé la réception.</returns>
    public async Task<bool> AnnounceAsync(PowerEventName powerEvent, CancellationToken cancellationToken)
    {
        var current = _policy.Current;
        if (current.IsLocalDefault || _identity?.Current is { Status: not Domain.Identity.InstallationStatus.Active })
        {
            return false;
        }

        var heartbeat = new HeartbeatDto
        {
            SentAt = _timeProvider.GetUtcNow().ToUniversalTime(),
            AgentVersion = _agentVersion,
            PolicyRevision = current.Revision,
            QueueDepth = await _outbox.CountPendingAsync(cancellationToken).ConfigureAwait(false),
            PowerEvent = powerEvent,
        };
        var contact = await _client.RecordContactAsync(heartbeat, cancellationToken).ConfigureAwait(false);
        return contact.Value is not null;
    }

    /// <inheritdoc />
    public async Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken)
    {
        var current = _policy.Current;
        if (current.IsLocalDefault)
        {
            return JobRunReport.Ok("Signe de vie non envoyé : agent non enrôlé.");
        }

        var heartbeat = new HeartbeatDto
        {
            SentAt = _timeProvider.GetUtcNow().ToUniversalTime(),
            AgentVersion = _agentVersion,
            PolicyRevision = current.Revision,
            QueueDepth = await _outbox.CountPendingAsync(cancellationToken).ConfigureAwait(false),
        };

        var contact = await _client.RecordContactAsync(heartbeat, cancellationToken).ConfigureAwait(false);
        if (contact.Value is null)
        {
            if (_identity is not null && contact.Failure is { } failure && DeliveryJob.IsRevocation(failure))
            {
                await _identity.ReportRevokedAsync(cancellationToken).ConfigureAwait(false);
                return new JobRunReport("Installation révoquée par le serveur : réenrôlement nécessaire.", [failure.Describe()]);
            }

            return new JobRunReport("Signe de vie non reçu par le serveur.", [contact.Failure?.Describe() ?? "Réponse absente."]);
        }

        var expected = contact.Value.PolicyRevision;
        if (expected <= current.Revision || expected == _lastRejectedRevision)
        {
            return JobRunReport.Ok($"Signe de vie reçu (file : {heartbeat.QueueDepth} lot(s)).");
        }

        var fetched = await _client.ReadPolicyAsync(cancellationToken).ConfigureAwait(false);
        if (fetched.Value is not { } policy)
        {
            return new JobRunReport($"Signe de vie reçu ; politique {expected} non lue.", [fetched.Failure?.Describe() ?? "Réponse absente."]);
        }

        var decision = _policy.Apply(policy.Revision, policy.HeartbeatSeconds, policy.SampleSeconds, policy.InventoryHours);
        if (decision.Applied && decision.Changed)
        {
            await _policyStore.SaveAppliedAsync(decision.Effective, cancellationToken).ConfigureAwait(false);
        }
        else if (!decision.Applied)
        {
            _lastRejectedRevision = Math.Max(decision.Revision, expected);
        }

        var warnings = new List<string>();
        if (decision.Revision >= 1)
        {
            var receipt = await _client.RecordPolicyResultAsync(decision, cancellationToken).ConfigureAwait(false);
            if (receipt.Value is null)
            {
                warnings.Add($"Résultat de politique non transmis : {receipt.Failure?.Describe()}.");
            }
        }

        var summary = decision.Applied
            ? $"Politique {decision.Revision} appliquée."
            : $"Politique {decision.Revision} refusée ({decision.RejectionCode}) ; politique {decision.Effective.Revision} conservée.";
        return new JobRunReport(summary, warnings);
    }
}
