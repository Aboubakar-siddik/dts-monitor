using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DtsMonitor.Agent.Infrastructure.Transport;

namespace DtsMonitor.Agent.Infrastructure.Tests;

/// <summary>Autorité de certification de test : CA locale, certificat serveur (127.0.0.1, localhost) et certificat client.</summary>
internal sealed class TestPki : IDisposable
{
    private TestPki()
    {
        var now = DateTimeOffset.UtcNow;
        var run = Guid.NewGuid().ToString("N")[..12];
        Authority = CreateAuthority($"CN=DTS Monitor Test CA {run}", now);
        OtherAuthority = CreateAuthority($"CN=DTS Monitor Test Autre CA {run}", now);
        Server = Issue(Authority, "CN=edge.test", now, serverAuth: true);
        Client = Issue(Authority, "CN=agent.test", now, serverAuth: false);
    }

    public X509Certificate2 Authority { get; }

    public X509Certificate2 OtherAuthority { get; }

    public X509Certificate2 Server { get; }

    public X509Certificate2 Client { get; }

    public static TestPki Create() => new();

    /// <summary>Signe une demande PKCS#10 (signature vérifiée) et renvoie le certificat client suivi de l'autorité, en PEM.</summary>
    public string SignRequest(string csrPem, DateTimeOffset notAfter)
    {
        var request = CertificateRequest.LoadSigningRequestPem(csrPem, HashAlgorithmName.SHA256, CertificateRequestLoadOptions.Default);
        request.CertificateExtensions.Clear();
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Authority, true, false));
        using var authorityKey = Authority.GetRSAPrivateKey()!;
        var generator = X509SignatureGenerator.CreateForRSA(authorityKey, RSASignaturePadding.Pkcs1);
        using var issued = request.Create(Authority.SubjectName, generator, DateTimeOffset.UtcNow.AddMinutes(-5), notAfter, RandomNumberGenerator.GetBytes(12));
        return issued.ExportCertificatePem() + "\n" + Authority.ExportCertificatePem() + "\n";
    }

    /// <summary>Indique si un certificat client a été délivré par l'autorité de test.</summary>
    public bool IsIssuedByAuthority(X509Certificate2 certificate)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(Authority);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    }

    /// <summary>
    /// Sous Windows, présenter une chaîne côté serveur recopie l'autorité dans le magasin « Autorités intermédiaires »
    /// de l'utilisateur : les certificats de ce test y sont retirés pour ne laisser aucune trace.
    /// </summary>
    public void Dispose()
    {
        var thumbprints = new[] { Authority, OtherAuthority, Server, Client }.Select(c => c.Thumbprint).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using (var store = new X509Store(StoreName.CertificateAuthority, StoreLocation.CurrentUser))
        {
            store.Open(OpenFlags.ReadWrite);
            foreach (var certificate in store.Certificates.Where(c => thumbprints.Contains(c.Thumbprint)).ToArray())
            {
                store.Remove(certificate);
                certificate.Dispose();
            }
        }

        Authority.Dispose();
        OtherAuthority.Dispose();
        Server.Dispose();
        Client.Dispose();
    }

    private static X509Certificate2 CreateAuthority(string subject, DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        using var created = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(1));
        return Persist(created);
    }

    private static X509Certificate2 Issue(X509Certificate2 authority, string subject, DateTimeOffset now, bool serverAuth)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid(serverAuth ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2")], false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, true, false));
        if (serverAuth)
        {
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            names.AddDnsName("localhost");
            request.CertificateExtensions.Add(names.Build());
        }

        using var issued = request.Create(authority, now.AddDays(-1), now.AddMonths(6), RandomNumberGenerator.GetBytes(12));
        using var withKey = issued.CopyWithPrivateKey(key);
        return Persist(withKey);
    }

    /// <summary>SChannel n'accepte pas les clés éphémères : la paire est réimportée depuis un PFX.</summary>
    private static X509Certificate2 Persist(X509Certificate2 certificate) =>
        X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
}

/// <summary>Requête reçue par le serveur de test.</summary>
internal sealed record ReceivedRequest(string Method, string Path, string Body, string? ClientThumbprint);

/// <summary>Serveur local de test : HTTPS sur 127.0.0.1, certificat client exigé, comportement programmable.</summary>
internal sealed class EdgeTestServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private EdgeTestServer(WebApplication app, Uri address)
    {
        _app = app;
        Address = address;
    }

    public Uri Address { get; }

    public ConcurrentQueue<ReceivedRequest> Requests { get; } = new();

    public Func<HttpContext, string, Task> Handler { get; set; } = (context, _) =>
    {
        context.Response.StatusCode = 404;
        return Task.CompletedTask;
    };

    public static async Task<EdgeTestServer> StartAsync(TestPki pki, bool sendAuthorityInChain = true, ClientCertificateMode clientCertificates = ClientCertificateMode.RequireCertificate)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(https =>
        {
            https.ServerCertificate = pki.Server;
            if (sendAuthorityInChain)
            {
                https.ServerCertificateChain = [pki.Authority];
            }

            https.ClientCertificateMode = clientCertificates;
            https.ClientCertificateValidation = (certificate, _, _) =>
                certificate.Thumbprint == pki.Client.Thumbprint || pki.IsIssuedByAuthority(certificate);
        })));

        var app = builder.Build();
        EdgeTestServer? server = null;
        app.Run(async context =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync(context.RequestAborted);
            server!.Requests.Enqueue(new ReceivedRequest(context.Request.Method, context.Request.Path, body, context.Connection.ClientCertificate?.Thumbprint));
            await server.Handler(context, body);
        });

        await app.StartAsync(TestContext.Current.CancellationToken);
        var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
        server = new EdgeTestServer(app, new Uri($"https://127.0.0.1:{port}/"));
        return server;
    }

    public static Task Json(HttpContext context, int status, string json, string contentType = "application/json")
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = contentType;
        return context.Response.WriteAsync(json);
    }

    public static Task Problem(HttpContext context, int status, string code, string? retryAfter = null)
    {
        if (retryAfter is not null)
        {
            context.Response.Headers.RetryAfter = retryAfter;
        }

        return Json(
            context,
            status,
            $$"""{"type":"urn:dts-monitor:problem:test","title":"Test","status":{{status}},"code":"{{code}}","traceId":"{{Guid.NewGuid()}}"}""",
            "application/problem+json");
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>Certificat client fixe.</summary>
internal sealed class FixedClientCertificate(X509Certificate2? certificate) : IClientCertificateSource
{
    public X509Certificate2? Current => certificate;
}
