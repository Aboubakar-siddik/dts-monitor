using System.Xml.Linq;

namespace PcSentinel.Architecture.Tests;

/// <summary>
/// Vérifie, à partir des fichiers .csproj, les dépendances autorisées entre projets Windows
/// (document de conception 3.2, section 3).
/// </summary>
public sealed class ProjectDependencyRulesTests
{
    private static readonly Dictionary<string, string[]> AllowedReferences = new()
    {
        ["PcSentinel.Contracts"] = [],
        ["PcSentinel.Windows.LocalChannel"] = [],
        ["PcSentinel.Agent.Domain"] = [],
        ["PcSentinel.Agent.Application"] = ["PcSentinel.Agent.Domain", "PcSentinel.Contracts"],
        ["PcSentinel.Agent.Infrastructure"] = ["PcSentinel.Agent.Application", "PcSentinel.Agent.Domain", "PcSentinel.Contracts"],
        ["PcSentinel.Agent.Service"] = ["PcSentinel.Agent.Infrastructure", "PcSentinel.Agent.Application", "PcSentinel.Windows.LocalChannel"],
        ["PcSentinel.Agent.Desktop"] = ["PcSentinel.Windows.LocalChannel"],
        ["PcSentinel.Console.Core"] = ["PcSentinel.Contracts"],
        ["PcSentinel.Console.Desktop"] = ["PcSentinel.Console.Core", "PcSentinel.Contracts"],
        ["PcSentinel.Server.Common"] = [],
        ["PcSentinel.Server.Host"] = ["PcSentinel.Server.Common"],
        ["PcSentinel.ServerManager.Desktop"] = ["PcSentinel.Server.Common"],
    };

    private static readonly Dictionary<string, string[]> ForbiddenPackages = new()
    {
        ["PcSentinel.Agent.Domain"] = ["Microsoft.Data.Sqlite", "System.Management", "Npgsql"],
        ["PcSentinel.Agent.Application"] = ["Microsoft.Data.Sqlite", "System.Management", "Npgsql"],
        ["PcSentinel.Agent.Desktop"] = ["Microsoft.Data.Sqlite", "Npgsql"],
        ["PcSentinel.Console.Core"] = ["Npgsql"],
        ["PcSentinel.Console.Desktop"] = ["Npgsql", "Microsoft.Data.Sqlite"],
        ["PcSentinel.Server.Common"] = ["Npgsql", "Microsoft.Data.Sqlite"],
        ["PcSentinel.Server.Host"] = ["Npgsql", "Microsoft.Data.Sqlite"],
        ["PcSentinel.ServerManager.Desktop"] = ["Npgsql"],
    };

    private static readonly string[] PortableProjects =
    [
        "PcSentinel.Contracts",
        "PcSentinel.Agent.Domain",
        "PcSentinel.Agent.Application",
        "PcSentinel.Console.Core",
    ];

    public static TheoryData<string> WindowsProjects => [.. AllowedReferences.Keys];

    [Fact]
    public void Chaque_projet_Windows_est_couvert_par_une_regle()
    {
        var projects = Directory
            .GetFiles(Path.Combine(RepositoryPaths.FindRoot().FullName, "src", "windows"), "*.csproj", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension)
            .Order()
            .ToArray();

        Assert.Equal(AllowedReferences.Keys.Order().ToArray(), projects);
    }

    [Theory]
    [MemberData(nameof(WindowsProjects))]
    public void Les_references_de_projet_respectent_les_dependances_autorisees(string project)
    {
        var references = ReadItems(project, "ProjectReference")
            .Select(path => Path.GetFileNameWithoutExtension(path.Replace('\\', Path.DirectorySeparatorChar)))
            .ToArray();

        var unexpected = references.Except(AllowedReferences[project]).ToArray();

        Assert.True(unexpected.Length == 0, $"{project} référence des projets non autorisés : {string.Join(", ", unexpected)}");
    }

    [Theory]
    [MemberData(nameof(WindowsProjects))]
    public void Les_paquets_interdits_ne_sont_pas_utilises(string project)
    {
        var forbidden = ForbiddenPackages.GetValueOrDefault(project, []);
        var used = ReadItems(project, "PackageReference").Intersect(forbidden, StringComparer.OrdinalIgnoreCase).ToArray();

        Assert.True(used.Length == 0, $"{project} utilise des paquets interdits : {string.Join(", ", used)}");
    }

    [Theory]
    [InlineData("PcSentinel.Contracts")]
    [InlineData("PcSentinel.Agent.Domain")]
    [InlineData("PcSentinel.Agent.Application")]
    [InlineData("PcSentinel.Console.Core")]
    public void Les_projets_metier_restent_independants_de_Windows(string project)
    {
        Assert.Contains(project, PortableProjects);
        var framework = LoadProject(project).Descendants("TargetFramework").Single().Value;

        Assert.Equal("net10.0", framework);
    }

    private static XDocument LoadProject(string project)
    {
        var path = Path.Combine(RepositoryPaths.FindRoot().FullName, "src", "windows", project, project + ".csproj");
        return XDocument.Load(path);
    }

    private static string[] ReadItems(string project, string itemName) =>
        LoadProject(project)
            .Descendants(itemName)
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>()
            .ToArray();
}
