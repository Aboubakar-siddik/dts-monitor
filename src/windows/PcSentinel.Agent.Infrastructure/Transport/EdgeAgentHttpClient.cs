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
    private static readonly MediaTypeHeaderValue JsonMediaType = new("application/json") { CharSet = "utf-8" };

    private readonly HttpClient _http;
    private readonly TimeProvider _timeProvider;

    /// <summary>Crée le client.</summary>
    /// <param name="http">Client créé par <see cref="AgentHttpClientFactory"/>.</param>
    /// <param name="timeProvider">Horloge (interprétation d'un Retry-After daté).</param>
    public EdgeAgentHttpClient(HttpClient http, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
        _timeProvider = timeProvider ?? TimeProvider.System;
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
        var response = await ExchangeAsync(HttpMethod.Post, BatchesPath, request, AgentJsonContext.Default.BatchRequestDto, AgentJsonContext.Default.BatchResultDto, cancellationToken).ConfigureAwait(false);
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
        return ExchangeAsync(HttpMethod.Post, ContactPath, heartbeat, AgentJsonContext.Default.HeartbeatDto, AgentJsonContext.Default.ContactDto, cancellationToken);
    }

    /// <inheritdoc />
    public Task<EdgeResponse<CollectionPolicyDto>> ReadPolicyAsync(CancellationToken cancellationToken) =>
        ExchangeAsync<object, CollectionPolicyDto>(HttpMethod.Get, PolicyPath, null, null, AgentJsonContext.Default.CollectionPolicyDto, cancellationToken);

    /// <inheritdoc />
    public Task<EdgeResponse<ReceiptDto>> RecordPolicyResultAsync(PolicyDecision decision, CancellationToken cancellationToken) =>
        ExchangeAsync(HttpMethod.Post, PolicyResultsPath, AgentContractMapper.ToDto(decision), AgentJsonContext.Default.ApplicationResultDto, AgentJsonContext.Default.ReceiptDto, cancellationToken);

    private async Task<EdgeResponse<TResponse>> ExchangeAsync<TRequest, TResponse>(
        HttpMethod method,
        string path,
        TRequest? body,
        JsonTypeInfo<TRequest>? requestType,
        JsonTypeInfo<TResponse> responseType,
        CancellationToken cancellationToken)
        where TResponse : class
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("application/problem+json");
        if (body is not null && requestType is not null)
        {
            request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, requestType));
            request.Content.Headers.ContentType = JsonMediaType;
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failure<TResponse>(new TransportFailure(TransportFailureKind.Timeout));
        }
        catch (HttpRequestException exception)
        {
            return Failure<TResponse>(new TransportFailure(IsTrustFailure(exception) ? TransportFailureKind.UntrustedServer : TransportFailureKind.Unreachable));
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.OK)
            {
                try
                {
                    var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    var value = await JsonSerializer.DeserializeAsync(stream, responseType, cancellationToken).ConfigureAwait(false);
                    return value is null
                        ? Failure<TResponse>(new TransportFailure(TransportFailureKind.InvalidResponse, 200))
                        : new EdgeResponse<TResponse>(value, null);
                }
                catch (JsonException)
                {
                    return Failure<TResponse>(new TransportFailure(TransportFailureKind.InvalidResponse, 200));
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException)
                {
                    // Réponse interrompue après l'en-tête : l'accusé est perdu.
                    return Failure<TResponse>(new TransportFailure(TransportFailureKind.Unreachable, 200));
                }
            }

            var status = (int)response.StatusCode;
            var code = await ReadProblemCodeAsync(response, cancellationToken).ConfigureAwait(false);
            var kind = status switch
            {
                401 => TransportFailureKind.Unauthorized,
                403 => TransportFailureKind.Forbidden,
                404 => TransportFailureKind.NotFound,
                429 => TransportFailureKind.Throttled,
                400 or 409 or 413 or 422 => TransportFailureKind.RequestRejected,
                >= 500 => TransportFailureKind.Unavailable,
                _ => TransportFailureKind.InvalidResponse,
            };
            var retryAfter = kind is TransportFailureKind.Throttled or TransportFailureKind.Unavailable ? ReadRetryAfter(response) : null;
            return Failure<TResponse>(new TransportFailure(kind, status, code, retryAfter));
        }
    }

    private static EdgeResponse<T> Failure<T>(TransportFailure failure)
        where T : class => new(null, failure);

    private static bool IsTrustFailure(HttpRequestException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is AuthenticationException)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync(AgentJsonContext.Default.ProblemDto, cancellationToken).ConfigureAwait(false);
            var code = problem?.Code?.Trim();
            return code is { Length: > 0 and <= 60 } ? code : null;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or HttpRequestException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        TimeSpan? delay = header?.Delta ?? (header?.Date is { } date ? date - _timeProvider.GetUtcNow() : null);
        if (delay is not { } value || value <= TimeSpan.Zero)
        {
            return null;
        }

        var maximum = TimeSpan.FromSeconds(86_400);
        return value > maximum ? maximum : value;
    }
}
