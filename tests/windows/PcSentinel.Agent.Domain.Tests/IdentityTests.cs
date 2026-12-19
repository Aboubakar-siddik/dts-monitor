using PcSentinel.Agent.Domain.Identity;

namespace PcSentinel.Agent.Domain.Tests;

public sealed class IdentityTests
{
    private const string Hex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

    [Theory]
    [InlineData(Hex)]
    [InlineData("A1:B2:C3:D4:E5:F6:07:18:29:3A:4B:5C:6D:7E:8F:90:A1:B2:C3:D4:E5:F6:07:18:29:3A:4B:5C:6D:7E:8F:90")]
    [InlineData("a1b2 c3d4 e5f6 0718 293a 4b5c 6d7e 8f90 a1b2 c3d4 e5f6 0718 293a 4b5c 6d7e 8f90")]
    public void Une_empreinte_saisie_est_normalisee(string text)
    {
        Assert.Equal(Hex.ToUpperInvariant(), TrustFingerprint.Parse(text).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a1b2")]
    [InlineData("z1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90")]
    public void Une_empreinte_incomplete_ou_invalide_est_refusee(string text)
    {
        Assert.False(TrustFingerprint.TryParse(text, out _));
    }

    [Theory]
    [InlineData("192.168.1.10:8443", "https://192.168.1.10:8443/")]
    [InlineData("https://monitoring.local", "https://monitoring.local/")]
    [InlineData("https://edge.exemple.fr:8443/pcs", "https://edge.exemple.fr:8443/pcs/")]
    public void Une_adresse_est_normalisee_en_HTTPS(string text, string expected)
    {
        Assert.Equal(expected, EdgeAddress.Parse(text).ToString());
    }

    [Theory]
    [InlineData("http://192.168.1.10:8443")]
    [InlineData("https://user:secret@edge.local")]
    [InlineData("https://edge.local/?code=123")]
    [InlineData("   ")]
    public void Une_adresse_non_conforme_est_refusee(string text)
    {
        Assert.False(EdgeAddress.TryParse(text, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void La_reference_de_cle_conserve_sa_protection()
    {
        var tpm = new KeyReference("PcSentinel-abc", KeyProtection.Tpm);
        var software = new KeyReference("PcSentinel-def", KeyProtection.Software);

        Assert.Equal("tpm:PcSentinel-abc", tpm.Serialize());
        Assert.Equal(tpm, KeyReference.Deserialize(tpm.Serialize()));
        Assert.Equal(software, KeyReference.Deserialize(software.Serialize()));
        Assert.Throws<FormatException>(() => KeyReference.Deserialize("PcSentinel-abc"));
    }

    [Fact]
    public void Le_texte_de_preuve_lie_la_demande_le_defi_et_le_serveur()
    {
        var requestId = Guid.Parse("0b3c2a7e-5d1f-4e8a-9c6b-1f2e3d4c5b6a");
        const string challenge = "q3Vb8H2nC0d9JkLm4PzR7sT1uWxY5aE6fGhIjKoQ0r8";

        var text = IdentityRules.ResumeProofText(requestId, challenge, TrustFingerprint.Parse(Hex));

        Assert.Equal($"PCS-ENROLLMENT-RESUME-V1\n0b3c2a7e-5d1f-4e8a-9c6b-1f2e3d4c5b6a\n{challenge}\n{Hex.ToUpperInvariant()}", text);
        Assert.Throws<ArgumentException>(() => IdentityRules.ResumeProofText(requestId, "court", TrustFingerprint.Parse(Hex)));
    }

    [Fact]
    public void Le_renouvellement_commence_45_jours_avant_l_echeance()
    {
        var expiresAt = TestMoments.Now.AddDays(120);

        Assert.False(IdentityRules.IsRenewalDue(expiresAt, TestMoments.Now.AddDays(74)));
        Assert.True(IdentityRules.IsRenewalDue(expiresAt, TestMoments.Now.AddDays(75)));
    }
}
