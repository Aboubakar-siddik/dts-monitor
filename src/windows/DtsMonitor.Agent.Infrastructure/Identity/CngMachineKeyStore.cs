using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Domain.Identity;

namespace DtsMonitor.Agent.Infrastructure.Identity;

/// <summary>
/// Clés ECDSA P-256 non exportables dans le magasin de clés Windows (CNG), liées au compte qui exécute l'agent (A2).
/// La clé est créée dans la puce TPM (Microsoft Platform Crypto Provider) lorsqu'elle est utilisable, sinon dans le
/// fournisseur logiciel avec interdiction d'exportation. Aucune primitive cryptographique n'est développée ici.
/// </summary>
public sealed class CngMachineKeyStore : IMachineKeyStore
{
    /// <summary>Préfixe des clés de l'agent.</summary>
    public const string DefaultPrefix = "DtsMonitor-";

    private static readonly CngProvider PlatformProvider = new("Microsoft Platform Crypto Provider");

    private readonly string _prefix;
    private readonly bool _preferTpm;

    /// <summary>Crée le magasin.</summary>
    /// <param name="prefix">Préfixe des noms de clés.</param>
    /// <param name="preferTpm">Essayer d'abord la puce TPM.</param>
    public CngMachineKeyStore(string prefix = DefaultPrefix, bool preferTpm = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        _prefix = prefix;
        _preferTpm = preferTpm;
    }

    /// <inheritdoc />
    public KeyReference CreateKey()
    {
        var name = _prefix + Guid.NewGuid().ToString("N");
        if (_preferTpm)
        {
            try
            {
                using var tpmKey = Create(name, PlatformProvider);
                return new KeyReference(name, KeyProtection.Tpm);
            }
            catch (CryptographicException)
            {
                // Puce TPM absente, désactivée ou indisponible pour ce compte : repli sur le fournisseur logiciel.
            }
        }

        using var softwareKey = Create(name, CngProvider.MicrosoftSoftwareKeyStorageProvider);
        return new KeyReference(name, KeyProtection.Software);
    }

    /// <inheritdoc />
    public string CreateCertificateRequest(KeyReference key, Guid subjectId)
    {
        using var ecdsa = OpenSigner(key);
        var request = new CertificateRequest(new X500DistinguishedName($"CN={subjectId:D}"), ecdsa, HashAlgorithmName.SHA256);
        return request.CreateSigningRequestPem();
    }

    /// <inheritdoc />
    public byte[] Sign(KeyReference key, ReadOnlySpan<byte> data)
    {
        using var ecdsa = OpenSigner(key);
        return ecdsa.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <inheritdoc />
    public bool Exists(KeyReference key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return CngKey.Exists(key.Name, ProviderOf(key));
    }

    /// <inheritdoc />
    public void Delete(KeyReference key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!Exists(key))
        {
            return;
        }

        using var cngKey = CngKey.Open(key.Name, ProviderOf(key));
        cngKey.Delete();
    }

    /// <inheritdoc />
    public CertificateInfo InspectCertificate(KeyReference key, string certificatePem)
    {
        using var leaf = ReadLeaf(certificatePem);
        using var certificateKey = leaf.GetECDsaPublicKey()
            ?? throw new CertificateMismatchException("Le certificat reçu ne porte pas de clé ECDSA.");
        using var ownKey = OpenSigner(key);
        if (!certificateKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(ownKey.ExportSubjectPublicKeyInfo()))
        {
            throw new CertificateMismatchException("Le certificat reçu porte une autre clé que celle de l'agent.");
        }

        return new CertificateInfo(
            new DateTimeOffset(leaf.NotBefore.ToUniversalTime(), TimeSpan.Zero),
            new DateTimeOffset(leaf.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            Convert.ToHexString(SHA256.HashData(leaf.RawData)));
    }

    /// <summary>Associe le certificat de l'installation à sa clé non exportable, pour l'authentification TLS.</summary>
    /// <param name="key">Clé de l'installation.</param>
    /// <param name="certificatePem">Certificat suivi de sa chaîne.</param>
    /// <returns>Certificat utilisable comme certificat client.</returns>
    public static X509Certificate2 LoadCertificateWithKey(KeyReference key, string certificatePem)
    {
        using var leaf = ReadLeaf(certificatePem);
        using var ecdsa = OpenSigner(key);
        return leaf.CopyWithPrivateKey(ecdsa);
    }

    private static CngProvider ProviderOf(KeyReference key) =>
        key.Protection == KeyProtection.Tpm ? PlatformProvider : CngProvider.MicrosoftSoftwareKeyStorageProvider;

    private static CngKey Create(string name, CngProvider provider) =>
        CngKey.Create(CngAlgorithm.ECDsaP256, name, new CngKeyCreationParameters
        {
            Provider = provider,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
            KeyCreationOptions = CngKeyCreationOptions.None,
        });

    private static ECDsaCng OpenSigner(KeyReference key)
    {
        ArgumentNullException.ThrowIfNull(key);
        using var cngKey = CngKey.Open(key.Name, ProviderOf(key));
        return new ECDsaCng(cngKey);
    }

    private static X509Certificate2 ReadLeaf(string certificatePem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(certificatePem);
        var certificates = new X509Certificate2Collection();
        try
        {
            certificates.ImportFromPem(certificatePem);
        }
        catch (CryptographicException exception)
        {
            throw new CertificateMismatchException("Certificat reçu illisible.", exception);
        }

        if (certificates.Count == 0)
        {
            throw new CertificateMismatchException("Aucun certificat dans la réponse.");
        }

        for (var index = 1; index < certificates.Count; index++)
        {
            certificates[index].Dispose();
        }

        return certificates[0];
    }
}
