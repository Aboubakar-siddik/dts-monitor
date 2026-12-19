using System.Net;
using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Infrastructure.Transport;

/// <summary>
/// Opérations d'enrôlement en HTTPS, sans certificat client. Chaque appel crée une connexion vérifiée par
/// l'empreinte fournie (A3) : aucune donnée n'est transmise à un serveur dont le certificat ne correspond pas.
/// </summary>
public sealed class EdgeEnrollmentHttpClient : IEnrollmentClient
{
    private const string EnrollmentsPath = "edge/v1/enrollments";
    private const string ChallengesPath = "edge/v1/enrollments/challenges";
    private const string ResumePath = "edge/v1/enrollments/resume";

    private readonly string _agentVersion;
    private readonly TimeProvider _timeProvider;

    /// <summary>Crée le client.</summary>
    /// <param name="agentVersion">Version de l'agent (en-tête User-Agent).</param>
    /// <param name="timeProvider">Horloge.</param>
    public EdgeEnrollmentHttpClient(string agentVersion, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentVersion);
        _agentVersion = agentVersion;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<TransportFailure?> VerifyServerAsync(EdgeAddress address, TrustFingerprint trust, CancellationToken cancellationToken)
    {
        using var http = Create(address, trust);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, string.Empty);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

            // Toute réponse HTTP prouve que la négociation TLS a abouti avec le certificat attendu.
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new TransportFailure(TransportFailureKind.Timeout);
        }
        catch (HttpRequestException exception)
        {
            return new TransportFailure(ContractHttpExchange.IsTrustFailure(exception) ? TransportFailureKind.UntrustedServer : TransportFailureKind.Unreachable);
        }
    }

    /// <inheritdoc />
    public async Task<EdgeResponse<EnrollmentDto>> EnrollAsync(EdgeAddress address, TrustFingerprint trust, EnrollmentRequestDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var http = Create(address, trust);
        return await new ContractHttpExchange(http, _timeProvider).ExchangeAsync(
            HttpMethod.Post, EnrollmentsPath, request, AgentJsonContext.Default.EnrollmentRequestDto, AgentJsonContext.Default.EnrollmentDto, cancellationToken, HttpStatusCode.Created).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<EdgeResponse<ChallengeDto>> RequestChallengeAsync(EdgeAddress address, TrustFingerprint trust, Guid requestId, CancellationToken cancellationToken)
    {
        using var http = Create(address, trust);
        return await new ContractHttpExchange(http, _timeProvider).ExchangeAsync(
            HttpMethod.Post, ChallengesPath, new ChallengeRequestDto { RequestId = requestId }, AgentJsonContext.Default.ChallengeRequestDto, AgentJsonContext.Default.ChallengeDto, cancellationToken, HttpStatusCode.Created).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<EdgeResponse<EnrollmentDto>> ResumeAsync(EdgeAddress address, TrustFingerprint trust, ResumeRequestDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var http = Create(address, trust);
        return await new ContractHttpExchange(http, _timeProvider).ExchangeAsync(
            HttpMethod.Post, ResumePath, request, AgentJsonContext.Default.ResumeRequestDto, AgentJsonContext.Default.EnrollmentDto, cancellationToken).ConfigureAwait(false);
    }

    private HttpClient Create(EdgeAddress address, TrustFingerprint trust)
    {
        ArgumentNullException.ThrowIfNull(address);
        return AgentHttpClientFactory.Create(address.Value, new ServerTrustAnchor(trust.Value, _timeProvider), NoClientCertificate.Instance, _agentVersion);
    }

    private sealed class NoClientCertificate : IClientCertificateSource
    {
        public static readonly NoClientCertificate Instance = new();

        public System.Security.Cryptography.X509Certificates.X509Certificate2? Current => null;
    }
}
