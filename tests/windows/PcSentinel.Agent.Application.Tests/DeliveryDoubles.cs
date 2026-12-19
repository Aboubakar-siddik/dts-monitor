using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Outbox;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Domain.Delivery;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Application.Tests;

/// <summary>Boîte d'envoi en mémoire qui reproduit les règles de la file durable (restauration à chaque lecture).</summary>
internal sealed class MemoryDeliveryOutbox(TimeProvider time) : IDeliveryOutbox
{
    private readonly List<Row> _rows = [];
    private long _sequence;

    public IReadOnlyList<Row> Rows => _rows;

    public IReadOnlyList<Guid> Add(int count)
    {
        var added = new List<Guid>();
        for (var index = 0; index < count; index++)
        {
            var row = new Row(Guid.CreateVersion7(), ++_sequence, time.GetUtcNow());
            _rows.Add(row);
            added.Add(row.Id);
        }

        return added;
    }

    public Task<OutboxReadResult> ReadDueAsync(int maxBatches, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var entries = _rows
            .Where(row => row.State == DeliveryState.Pending && now >= row.NextAttemptAt)
            .OrderBy(row => row.Sequence)
            .Take(maxBatches)
            .Select(row => new OutboxEntry(
                BatchDelivery.Restore(new BatchId(row.Id), row.Sequence, row.QueuedAt, DeliveryState.Pending, row.Attempts, row.NextAttemptAt, null),
                new LocalBatchDto { Id = row.Id, Sequence = row.Sequence, Payload = new MeasurementsPayloadDto { Observations = [] } }))
            .ToArray();
        return Task.FromResult(new OutboxReadResult(entries, 0));
    }

    public Task SaveOutcomesAsync(IReadOnlyCollection<BatchDelivery> deliveries, CancellationToken cancellationToken)
    {
        foreach (var delivery in deliveries)
        {
            var row = _rows.Single(r => r.Id == delivery.BatchId.Value && r.State == DeliveryState.Pending);
            if (delivery.State == DeliveryState.Confirmed)
            {
                _rows.Remove(row);
                continue;
            }

            row.State = delivery.State;
            row.Attempts = delivery.Attempts;
            row.NextAttemptAt = delivery.NextAttemptAt;
            row.LastCode = delivery.LastCode;
        }

        return Task.CompletedTask;
    }

    public Task<int> CountPendingAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_rows.Count(row => row.State == DeliveryState.Pending));

    internal sealed class Row(Guid id, long sequence, DateTimeOffset queuedAt)
    {
        public Guid Id { get; } = id;

        public long Sequence { get; } = sequence;

        public DateTimeOffset QueuedAt { get; } = queuedAt;

        public DeliveryState State { get; set; } = DeliveryState.Pending;

        public int Attempts { get; set; }

        public DateTimeOffset NextAttemptAt { get; set; } = queuedAt;

        public string? LastCode { get; set; }
    }
}

/// <summary>Client du serveur local programmable ; enregistre les enveloppes reçues.</summary>
internal sealed class ScriptedEdgeClient : IEdgeAgentClient
{
    public List<IReadOnlyList<Guid>> Envelopes { get; } = [];

    public List<HeartbeatDto> Heartbeats { get; } = [];

    public List<PolicyDecision> PolicyResults { get; } = [];

    public int PolicyReads { get; private set; }

    public Func<IReadOnlyList<LocalBatchDto>, BatchSendResult> OnSend { get; set; } = AcceptAll;

    public Func<HeartbeatDto, EdgeResponse<ContactDto>> OnContact { get; set; } =
        heartbeat => new(new ContactDto { ReceivedAt = heartbeat.SentAt, PolicyRevision = heartbeat.PolicyRevision }, null);

    public Func<EdgeResponse<CollectionPolicyDto>> OnReadPolicy { get; set; } = () => new(null, new TransportFailure(TransportFailureKind.NotFound, 404));

    public static BatchSendResult AcceptAll(IReadOnlyList<LocalBatchDto> batches) =>
        new(batches.ToDictionary(b => new BatchId(b.Id), _ => DeliveryOutcome.Accepted()), [], null);

    public static BatchSendResult Fail(TransportFailureKind kind, int? status = null, string? code = null, TimeSpan? retryAfter = null) =>
        BatchSendResult.Failed(new TransportFailure(kind, status, code, retryAfter));

    public Task<BatchSendResult> SendBatchesAsync(IReadOnlyList<LocalBatchDto> batches, CancellationToken cancellationToken)
    {
        Envelopes.Add(batches.Select(b => b.Id).ToArray());
        return Task.FromResult(OnSend(batches));
    }

    public Task<EdgeResponse<ContactDto>> RecordContactAsync(HeartbeatDto heartbeat, CancellationToken cancellationToken)
    {
        Heartbeats.Add(heartbeat);
        return Task.FromResult(OnContact(heartbeat));
    }

    public Task<EdgeResponse<CollectionPolicyDto>> ReadPolicyAsync(CancellationToken cancellationToken)
    {
        PolicyReads++;
        return Task.FromResult(OnReadPolicy());
    }

    public List<RenewalRequestDto> Renewals { get; } = [];

    public Func<RenewalRequestDto, EdgeResponse<RenewedCertificateDto>> OnRenew { get; set; } =
        _ => new(null, new TransportFailure(TransportFailureKind.Unavailable, 503));

    public Task<EdgeResponse<RenewedCertificateDto>> RenewCertificateAsync(RenewalRequestDto request, CancellationToken cancellationToken)
    {
        Renewals.Add(request);
        return Task.FromResult(OnRenew(request));
    }

    public Task<EdgeResponse<ReceiptDto>> RecordPolicyResultAsync(PolicyDecision decision, CancellationToken cancellationToken)
    {
        PolicyResults.Add(decision);
        return Task.FromResult(new EdgeResponse<ReceiptDto>(new ReceiptDto { Id = Guid.NewGuid(), Revision = decision.Revision, RecordedAt = DateTimeOffset.UtcNow }, null));
    }
}

/// <summary>Conservation de politique en mémoire.</summary>
internal sealed class MemoryPolicyStore : IPolicyStore
{
    public List<CollectionPolicy> Saved { get; } = [];

    public Task SaveAppliedAsync(CollectionPolicy policy, CancellationToken cancellationToken)
    {
        Saved.Add(policy);
        return Task.CompletedTask;
    }

    public Task<CollectionPolicy?> LoadActiveAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Saved.LastOrDefault());
}
