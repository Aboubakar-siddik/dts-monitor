using System.Globalization;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DtsMonitor.Agent.Infrastructure.Transport;

/// <summary>
/// Confiance dans le serveur local par empreinte SHA-256 (décision A3) : celle de l'autorité locale ou celle du
/// certificat du serveur, transmise hors bande avec le code d'enrôlement. Aucune exception de certificat n'est
/// possible : le nom d'hôte doit correspondre, la chaîne doit être valide jusqu'à l'élément de confiance.
/// </summary>
public sealed class ServerTrustAnchor
{
    private readonly byte[] _fingerprint;
    private readonly TimeProvider _timeProvider;

    /// <summary>Crée l'ancre de confiance.</summary>
    /// <param name="sha256Fingerprint">Empreinte SHA-256 en hexadécimal (64 caractères, séparateurs « : » ou espaces admis).</param>
    /// <param name="timeProvider">Horloge de vérification des dates de validité.</param>
    public ServerTrustAnchor(string sha256Fingerprint, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Fingerprint);
        var hex = new string(sha256Fingerprint.Where(character => character is not (':' or ' ' or '-')).ToArray());
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("L'empreinte doit comporter 32 octets en hexadécimal (SHA-256).", nameof(sha256Fingerprint));
        }

        _fingerprint = Convert.FromHexString(hex);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Empreinte en hexadécimal majuscule.</summary>
    public string Fingerprint => Convert.ToHexString(_fingerprint);

    /// <summary>Calcule l'empreinte SHA-256 d'un certificat.</summary>
    /// <param name="certificate">Certificat.</param>
    /// <returns>Empreinte en hexadécimal majuscule.</returns>
    public static string FingerprintOf(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexString(SHA256.HashData(certificate.RawData));
    }

    /// <summary>Vérifie le certificat présenté par le serveur (rappel de validation TLS).</summary>
    /// <param name="certificate">Certificat du serveur.</param>
    /// <param name="chain">Chaîne construite par le système, contenant les certificats envoyés par le serveur.</param>
    /// <param name="errors">Erreurs relevées par le système.</param>
    /// <returns><see langword="true"/> si le serveur est digne de confiance.</returns>
    public bool Validate(X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (certificate is null || errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable) || errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            return false;
        }

        using var leaf = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        var candidates = new List<X509Certificate2> { leaf };
        if (chain is not null)
        {
            candidates.AddRange(chain.ChainPolicy.ExtraStore);
            candidates.AddRange(chain.ChainElements.Select(element => element.Certificate));
        }

        var anchor = candidates.FirstOrDefault(candidate => CryptographicOperations.FixedTimeEquals(SHA256.HashData(candidate.RawData), _fingerprint));
        if (anchor is null)
        {
            return false;
        }

        var now = _timeProvider.GetLocalNow().DateTime;
        if (anchor.RawData.AsSpan().SequenceEqual(leaf.RawData))
        {
            return leaf.NotBefore <= now && now <= leaf.NotAfter;
        }

        using var verification = new X509Chain();
        verification.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        verification.ChainPolicy.CustomTrustStore.Add(anchor);
        verification.ChainPolicy.ExtraStore.AddRange(candidates.ToArray());
        verification.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        verification.ChainPolicy.VerificationTime = now;
        verification.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        return verification.Build(leaf);
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"SHA-256 {Fingerprint}");
}
