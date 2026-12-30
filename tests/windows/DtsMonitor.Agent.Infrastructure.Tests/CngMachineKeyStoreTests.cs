using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Infrastructure.Identity;

namespace DtsMonitor.Agent.Infrastructure.Tests;

/// <summary>Clés réelles dans le magasin de clés Windows du poste de test (puce TPM si disponible).</summary>
[Trait("Category", "Windows")]
public sealed class CngMachineKeyStoreTests : IDisposable
{
    private readonly TrackingKeyStore _keys = new();
    private readonly TestPki _pki = TestPki.Create();

    public void Dispose()
    {
        _keys.Dispose();
        _pki.Dispose();
    }

    [Fact]
    [Trait("Category", "Poste")]
    public void La_cle_est_creee_dans_la_puce_TPM_de_ce_poste_et_n_est_pas_exportable()
    {
        var key = _keys.CreateKey();

        // Le poste de développement dispose d'un module TPM 2.0 fonctionnel (constaté en tâche 4.8).
        Assert.Equal(KeyProtection.Tpm, key.Protection);
        using var cngKey = CngKey.Open(key.Name, new CngProvider("Microsoft Platform Crypto Provider"));
        Assert.Equal(CngExportPolicies.None, cngKey.ExportPolicy & (CngExportPolicies.AllowExport | CngExportPolicies.AllowPlaintextExport));
        Assert.ThrowsAny<CryptographicException>(() => cngKey.Export(CngKeyBlobFormat.EccPrivateBlob));
    }

    [Fact]
    public void Le_repli_logiciel_produit_aussi_une_cle_non_exportable()
    {
        var store = new CngMachineKeyStore("DtsMonitorTest-", preferTpm: false);
        var key = store.CreateKey();
        try
        {
            Assert.Equal(KeyProtection.Software, key.Protection);
            using var cngKey = CngKey.Open(key.Name, CngProvider.MicrosoftSoftwareKeyStorageProvider);
            Assert.ThrowsAny<CryptographicException>(() => cngKey.Export(CngKeyBlobFormat.EccPrivateBlob));
        }
        finally
        {
            store.Delete(key);
        }
    }

    [Fact]
    public void La_demande_de_certificat_prouve_la_possession_de_la_cle()
    {
        var key = _keys.CreateKey();
        var subject = Guid.NewGuid();

        var pem = _keys.CreateCertificateRequest(key, subject);
        var request = CertificateRequest.LoadSigningRequestPem(pem, HashAlgorithmName.SHA256, CertificateRequestLoadOptions.Default);

        Assert.StartsWith("-----BEGIN CERTIFICATE REQUEST-----", pem, StringComparison.Ordinal);
        Assert.Equal($"CN={subject:D}", request.SubjectName.Name);
        Assert.Equal("1.2.840.10045.2.1", request.PublicKey.Oid.Value);
    }

    [Fact]
    public void La_signature_P1363_se_verifie_avec_la_cle_publique_du_certificat()
    {
        var key = _keys.CreateKey();
        var certificatePem = _pki.SignRequest(_keys.CreateCertificateRequest(key, Guid.NewGuid()), DateTimeOffset.UtcNow.AddDays(120));
        var data = "DTS-ENROLLMENT-RESUME-V1\nexemple"u8.ToArray();

        var signature = _keys.Sign(key, data);
        using var certificate = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(certificatePem);
        using var publicKey = certificate.GetECDsaPublicKey()!;

        Assert.Equal(64, signature.Length);
        Assert.True(publicKey.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    [Fact]
    public void Un_certificat_est_accepte_seulement_s_il_porte_la_cle_de_l_agent()
    {
        var key = _keys.CreateKey();
        var other = _keys.CreateKey();
        var notAfter = DateTimeOffset.UtcNow.AddDays(120);
        var certificatePem = _pki.SignRequest(_keys.CreateCertificateRequest(key, Guid.NewGuid()), notAfter);

        var info = _keys.InspectCertificate(key, certificatePem);

        Assert.InRange(info.NotAfter, notAfter.AddSeconds(-1), notAfter.AddSeconds(1));
        Assert.Throws<CertificateMismatchException>(() => _keys.InspectCertificate(other, certificatePem));
        Assert.Throws<CertificateMismatchException>(() => _keys.InspectCertificate(key, "pas un certificat"));
    }

    [Fact]
    public void Une_cle_supprimee_n_existe_plus()
    {
        var key = _keys.CreateKey();

        _keys.Delete(key);

        Assert.False(_keys.Exists(key));
        _keys.Delete(key);
    }
}
