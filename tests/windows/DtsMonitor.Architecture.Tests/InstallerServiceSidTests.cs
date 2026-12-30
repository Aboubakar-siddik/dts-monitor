using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DtsMonitor.Architecture.Tests;

/// <summary>
/// Les installateurs accordent les droits des dossiers de données au SID du service (S-1-5-80-…), écrit en dur car
/// le service n'existe pas encore au moment où les dossiers sont créés. Ce SID dérive du nom du service : il doit être
/// recalculé à chaque renommage (incident du renommage DTS Monitor, ADR 0015).
/// </summary>
public sealed partial class InstallerServiceSidTests
{
    [Theory]
    [InlineData("windows-agent")]
    [InlineData("windows-server")]
    public void Le_SID_des_droits_du_dossier_de_donnees_est_celui_du_service_installe(string installer)
    {
        var path = Path.Combine(RepositoryPaths.FindRoot().FullName, "deploy", installer, "Package.wxs");
        var package = File.ReadAllText(path);

        var serviceName = ServiceInstallName().Match(package).Groups["name"].Value;
        var sids = ServiceSid().Matches(package).Select(match => match.Value).Distinct().ToList();

        Assert.False(string.IsNullOrEmpty(serviceName), $"Aucun service installé dans {path}.");
        Assert.Equal([ServiceSidOf(serviceName)], sids);
    }

    [Fact]
    public void Le_calcul_du_SID_de_service_suit_la_regle_de_Windows()
    {
        // Valeur relevée avec « sc.exe showsid DtsMonitorAgent » sur le poste de développement.
        Assert.Equal("S-1-5-80-794490011-986468578-3928637570-31972421-803779170", ServiceSidOf("DtsMonitorAgent"));
    }

    /// <summary>SID de service Windows : S-1-5-80 suivi du SHA-1 du nom en majuscules (UTF-16), en 5 entiers.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350", Justification = "Algorithme imposé par Windows pour dériver le SID d'un service ; aucun usage de sécurité.")]
    private static string ServiceSidOf(string serviceName)
    {
        var digest = SHA1.HashData(Encoding.Unicode.GetBytes(serviceName.ToUpperInvariant()));
        var parts = Enumerable.Range(0, 5).Select(index => BitConverter.ToUInt32(digest, index * 4));
        return "S-1-5-80-" + string.Join('-', parts);
    }

    [GeneratedRegex("<ServiceInstall[^>]*?Name=\"(?<name>[^\"]+)\"", RegexOptions.Singleline)]
    private static partial Regex ServiceInstallName();

    [GeneratedRegex(@"S-1-5-80-[0-9-]+[0-9]")]
    private static partial Regex ServiceSid();
}
