using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace PcSentinel.Agent.Infrastructure.Transport;

/// <summary>Fournit le certificat client de l'installation (identité de l'agent, tâche 4.8).</summary>
public interface IClientCertificateSource
{
    /// <summary>Certificat en vigueur, avec accès à sa clé privée, ou <see langword="null"/> si l'agent n'est pas enrôlé.</summary>
    X509Certificate2? Current { get; }
}

/// <summary>Crée le client HTTPS de l'agent : TLS 1.2 ou 1.3, certificat client, confiance par empreinte, délais bornés.</summary>
public static class AgentHttpClientFactory
{
    /// <summary>Délai maximal d'un échange.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Délai maximal d'établissement de la connexion.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Taille maximale d'une réponse lue en mémoire.</summary>
    public const int MaxResponseBytes = 1024 * 1024;

    /// <summary>Crée le client.</summary>
    /// <param name="edgeAddress">Adresse du serveur local, en HTTPS (par exemple https://192.168.1.10:8443/).</param>
    /// <param name="trust">Empreinte de confiance du serveur.</param>
    /// <param name="certificates">Certificat client.</param>
    /// <param name="agentVersion">Version de l'agent, pour l'en-tête User-Agent.</param>
    /// <returns>Client prêt, à conserver pendant la vie du service.</returns>
    public static HttpClient Create(Uri edgeAddress, ServerTrustAnchor trust, IClientCertificateSource certificates, string agentVersion)
    {
        ArgumentNullException.ThrowIfNull(edgeAddress);
        ArgumentNullException.ThrowIfNull(trust);
        ArgumentNullException.ThrowIfNull(certificates);
        ArgumentException.ThrowIfNullOrWhiteSpace(agentVersion);
        if (!edgeAddress.IsAbsoluteUri || edgeAddress.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("L'adresse du serveur local doit être une adresse HTTPS absolue.", nameof(edgeAddress));
        }

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = ConnectTimeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            SslOptions =
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback = (_, certificate, chain, errors) => trust.Validate(certificate, chain, errors),
                LocalCertificateSelectionCallback = (_, _, _, _, _) => certificates.Current!,
            },
        };

        var baseAddress = edgeAddress.AbsoluteUri.EndsWith('/') ? edgeAddress : new Uri(edgeAddress.AbsoluteUri + "/");
        var client = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = baseAddress,
            Timeout = RequestTimeout,
            MaxResponseContentBufferSize = MaxResponseBytes,
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"PcSentinel-Agent/{agentVersion}");
        return client;
    }
}
