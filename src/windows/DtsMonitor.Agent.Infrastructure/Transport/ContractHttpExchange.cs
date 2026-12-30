using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DtsMonitor.Agent.Application.Delivery;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Infrastructure.Transport;

/// <summary>
/// Échange JSON conforme au contrat : toute réponse est traduite en valeur ou en échec typé (nature, code HTTP,
/// code du serveur, délai demandé). Aucune exception réseau ne remonte, hors annulation demandée par l'appelant.
/// </summary>
internal sealed class ContractHttpExchange(HttpClient http, TimeProvider timeProvider)
{
    private static readonly MediaTypeHeaderValue JsonMediaType = new("application/json") { CharSet = "utf-8" };

    /// <summary>Indique si une exception révèle un refus du certificat du serveur.</summary>
    /// <param name="exception">Exception.</param>
    /// <returns><see langword="true"/> pour un échec d'authentification TLS.</returns>
    public static bool IsTrustFailure(HttpRequestException exception)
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

    /// <summary>Envoie une requête et traduit la réponse.</summary>
    /// <typeparam name="TRequest">Type du corps.</typeparam>
    /// <typeparam name="TResponse">Type de la réponse attendue.</typeparam>
    /// <param name="method">Méthode HTTP.</param>
    /// <param name="path">Chemin relatif.</param>
    /// <param name="body">Corps, ou <see langword="null"/>.</param>
    /// <param name="requestType">Métadonnées du corps.</param>
    /// <param name="responseType">Métadonnées de la réponse.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <param name="success">Code HTTP de succès attendu.</param>
    /// <returns>Réponse ou échec.</returns>
    public async Task<EdgeResponse<TResponse>> ExchangeAsync<TRequest, TResponse>(
        HttpMethod method,
        string path,
        TRequest? body,
        JsonTypeInfo<TRequest>? requestType,
        JsonTypeInfo<TResponse> responseType,
        CancellationToken cancellationToken,
        HttpStatusCode success = HttpStatusCode.OK)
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
            response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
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
            if (response.StatusCode == success)
            {
                try
                {
                    var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    var value = await JsonSerializer.DeserializeAsync(stream, responseType, cancellationToken).ConfigureAwait(false);
                    return value is null
                        ? Failure<TResponse>(new TransportFailure(TransportFailureKind.InvalidResponse, (int)success))
                        : new EdgeResponse<TResponse>(value, null);
                }
                catch (JsonException)
                {
                    return Failure<TResponse>(new TransportFailure(TransportFailureKind.InvalidResponse, (int)success));
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException)
                {
                    // Réponse interrompue après l'en-tête : l'accusé est perdu.
                    return Failure<TResponse>(new TransportFailure(TransportFailureKind.Unreachable, (int)success));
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
        TimeSpan? delay = header?.Delta ?? (header?.Date is { } date ? date - timeProvider.GetUtcNow() : null);
        if (delay is not { } value || value <= TimeSpan.Zero)
        {
            return null;
        }

        var maximum = TimeSpan.FromSeconds(86_400);
        return value > maximum ? maximum : value;
    }
}
