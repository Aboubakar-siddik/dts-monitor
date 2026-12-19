using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Infrastructure.Transport;

/// <summary>
/// Implémentation HTTPS des opérations agent du contrat. Toute réponse est traduite : résultat par lot, ou échec
/// de la requête entière avec sa nature et le délai éventuel demandé par le serveur. Aucune exception réseau ne
/// remonte au-delà, hors annulation demandée par l'appelant.
/// </summary>
public sealed class EdgeAgentHttpClient : IEdgeAgentClient
{
    private const string BatchesPath = "edge/v1/agent/batches";
    private const string ContactPath = "edge/v1/agent/contact";
    private const string PolicyPath = "edge/v1/agent/policy";
    private const string PolicyResultsPath = "edge/v1/agent/policy-results";
    private const string CertificatePath = "edge/v1/agent/certificate";

    private readonly ContractHttpExchange _exchange;

    /// <summary>Crée le client.</summary>
    /// <param name="http">Client créé par <see cref="AgentHttpClientFactory"/>.</param>
    /// <param name="timeProvider">Horloge (interprétation d'un Retry-After daté).</param>
    public EdgeAgentHttpClient(HttpClient http, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        _exchange = new ContractHttpExchange(http, timeProvider ?? TimeProvider.System);
    }

    /// <inheritdoc />
    public async Task<BatchSendResult> SendBatchesAsync(IReadOnlyList<LocalBatchDto> batches, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batches);
        if (batches.Count is 0 or > 50)
        {
            throw new ArgumentException("Une enveloppe contient de 1 à 50 lots.", nameof(batches));
        }

        var request = new BatchRequestDto { Batches = batches };
        var response = await _exchange.ExchangeAsync(HttpMethod.Post, BatchesPath, request, AgentJsonContext.Default.BatchRequestDto, AgentJsonContext.Default.BatchResultDto, cancellationToken).ConfigureAwait(false);
        if (response.Value is null)
        {
            return BatchSendResult.Failed(response.Failure!);
        }

        var interpretation = AgentContractMapper.Interpret(response.Value, batches.Select(batch => new BatchId(batch.Id)).ToArray());
        return new BatchSendResult(interpretation.Outcomes, interpretation.Anomalies, null);
    }

    /// <inheritdoc />
    public Task<EdgeResponse<ContactDto>> RecordContactAsync(HeartbeatDto heartbeat, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heartbeat);
        return _exchange.ExchangeAsync(HttpMethod.Post, ContactPath, heartbeat, AgentJsonContext.Default.HeartbeatDto, AgentJsonContext.Default.ContactDto, cancellationToken);
    }

    /// <inheritdoc />
    public Task<EdgeResponse<CollectionPolicyDto>> ReadPolicyAsync(CancellationToken cancellationToken) =>
        _exchange.ExchangeAsync<object, CollectionPolicyDto>(HttpMethod.Get, PolicyPath, null, null, AgentJsonContext.Default.CollectionPolicyDto, cancellationToken);

    /// <inheritdoc />
    public Task<EdgeResponse<ReceiptDto>> RecordPolicyResultAsync(PolicyDecision decision, CancellationToken cancellationToken) =>
        _exchange.ExchangeAsync(HttpMethod.Post, PolicyResultsPath, AgentContractMapper.ToDto(decision), AgentJsonContext.Default.ApplicationResultDto, AgentJsonContext.Default.ReceiptDto, cancellationToken);

    /// <inheritdoc />
    public Task<EdgeResponse<RenewedCertificateDto>> RenewCertificateAsync(RenewalRequestDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _exchange.ExchangeAsync(HttpMethod.Post, CertificatePath, request, AgentJsonContext.Default.RenewalRequestDto, AgentJsonContext.Default.RenewedCertificateDto, cancellationToken);
    }
}
