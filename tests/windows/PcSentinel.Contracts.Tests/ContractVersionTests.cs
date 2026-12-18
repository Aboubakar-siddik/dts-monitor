using System.Text.Json;

namespace PcSentinel.Contracts.Tests;

public sealed class ContractVersionTests
{
    [Fact]
    public void Version_declaree_correspond_au_contrat_OpenAPI_de_reference()
    {
        var contractPath = Path.Combine(RepositoryPaths.FindRoot().FullName, "contracts", "openapi", "pc-sentinel.openapi.json");
        using var document = JsonDocument.Parse(File.ReadAllText(contractPath));

        var versionInFile = document.RootElement.GetProperty("info").GetProperty("version").GetString();

        Assert.Equal(ContractInfo.Version, versionInFile);
    }
}
