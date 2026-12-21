using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Service;

/// <summary>Client utilisé hors installation active : aucune opération authentifiée n'est possible.</summary>
internal sealed class UnavailableEdgeClient : IEdgeAgentClient
{
    public static readonly UnavailableEdgeClient Instance = new();

    private static readonly TransportFailure NotEnrolled = new(TransportFailureKind.Unauthorized, Code: "NOT_ENROLLED");

    public Task<BatchSendResult> SendBatchesAsync(IReadOnlyList<LocalBatchDto> batches, CancellationToken cancellationToken) =>
        Task.FromResult(BatchSendResult.Failed(NotEnrolled));

    public Task<EdgeResponse<ContactDto>> RecordContactAsync(HeartbeatDto heartbeat, CancellationToken cancellationToken) =>
        Task.FromResult(new EdgeResponse<ContactDto>(null, NotEnrolled));

    public Task<EdgeResponse<CollectionPolicyDto>> ReadPolicyAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new EdgeResponse<CollectionPolicyDto>(null, NotEnrolled));

    public Task<EdgeResponse<ReceiptDto>> RecordPolicyResultAsync(PolicyDecision decision, CancellationToken cancellationToken) =>
        Task.FromResult(new EdgeResponse<ReceiptDto>(null, NotEnrolled));

    public Task<EdgeResponse<RenewedCertificateDto>> RenewCertificateAsync(RenewalRequestDto request, CancellationToken cancellationToken) =>
        Task.FromResult(new EdgeResponse<RenewedCertificateDto>(null, NotEnrolled));
}
