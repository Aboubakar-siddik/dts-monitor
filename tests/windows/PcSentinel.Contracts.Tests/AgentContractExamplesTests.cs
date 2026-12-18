using System.Text.Json;
using System.Text.Json.Nodes;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Contracts.Tests;

/// <summary>
/// Vérifie que la sérialisation C# produit exactement les exemples versionnés, eux-mêmes validés contre le contrat
/// par les tests TypeScript. Pour régénérer après une évolution volontaire : PC_SENTINEL_UPDATE_EXAMPLES=1.
/// </summary>
public sealed class AgentContractExamplesTests
{
    private static readonly JsonSerializerOptions Indented = new(AgentJsonContext.Default.Options)
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static bool UpdateRequested =>
        Environment.GetEnvironmentVariable("PC_SENTINEL_UPDATE_EXAMPLES") == "1";

    private static string ExamplesDirectory =>
        Path.Combine(RepositoryPaths.FindRoot().FullName, "contracts", "examples", "agent");

    public static TheoryData<string> ExampleFiles => [.. AgentExamples.All.Select(example => example.File)];

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void La_serialisation_produit_l_exemple_versionne(string file)
    {
        var example = AgentExamples.All.Single(item => item.File == file);
        var produced = JsonSerializer.Serialize(example.Value, example.Value.GetType(), Indented) + "\n";
        var path = Path.Combine(ExamplesDirectory, file);

        if (UpdateRequested)
        {
            Directory.CreateDirectory(ExamplesDirectory);
            File.WriteAllText(path, produced);
        }

        Assert.True(File.Exists(path), $"Exemple absent : {file}. Lancer les tests avec PC_SENTINEL_UPDATE_EXAMPLES=1.");
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), produced);
    }

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void L_exemple_versionne_se_relit_sans_perte(string file)
    {
        var example = AgentExamples.All.Single(item => item.File == file);
        var text = File.ReadAllText(Path.Combine(ExamplesDirectory, file));

        var value = JsonSerializer.Deserialize(text, example.Value.GetType(), AgentJsonContext.Default.Options);
        var reserialized = JsonSerializer.Serialize(value, example.Value.GetType(), Indented) + "\n";

        Assert.Equal(text.ReplaceLineEndings("\n"), reserialized);
    }

    [Fact]
    public void Le_manifeste_associe_chaque_exemple_a_son_schema()
    {
        var manifest = new JsonObject();
        foreach (var (file, schema, _) in AgentExamples.All)
        {
            manifest[file] = schema;
        }

        var produced = manifest.ToJsonString(Indented) + "\n";
        var path = Path.Combine(ExamplesDirectory, "manifest.json");
        if (UpdateRequested)
        {
            File.WriteAllText(path, produced);
        }

        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), produced);
    }

    [Fact]
    public void Les_dates_sont_ecrites_en_UTC_avec_le_suffixe_Z()
    {
        var heartbeat = new HeartbeatDto
        {
            SentAt = new DateTimeOffset(2026, 12, 18, 9, 30, 15, TimeSpan.FromHours(1)),
            AgentVersion = "0.1.0",
            PolicyRevision = 1,
            QueueDepth = 0,
        };

        var json = JsonSerializer.Serialize(heartbeat, AgentJsonContext.Default.HeartbeatDto);

        Assert.Contains("\"sentAt\":\"2026-12-18T08:30:15Z\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Une_date_sans_fuseau_est_refusee_a_la_lecture()
    {
        const string json = """{"receivedAt":"2026-12-18T08:00:00","policyRevision":1}""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, AgentJsonContext.Default.ContactDto));
    }

    [Theory]
    [InlineData("/edge/v1/agent/batches", "BatchRequest")]
    public void L_exemple_de_requete_du_contrat_se_relit_sans_perte(string path, string schema)
    {
        Assert.Equal("BatchRequest", schema);
        var original = ContractOperation(path)["requestBody"]!["content"]!["application/json"]!["example"]!;

        var value = JsonSerializer.Deserialize(original.ToJsonString(), AgentJsonContext.Default.BatchRequestDto);
        var roundTrip = JsonNode.Parse(JsonSerializer.Serialize(value, AgentJsonContext.Default.BatchRequestDto));

        Assert.True(JsonNode.DeepEquals(original, roundTrip), roundTrip?.ToJsonString());
    }

    [Fact]
    public void L_exemple_de_reponse_du_contrat_se_relit_sans_perte()
    {
        var original = ContractOperation("/edge/v1/agent/batches")["responses"]!["200"]!["content"]!["application/json"]!["example"]!;

        var value = JsonSerializer.Deserialize(original.ToJsonString(), AgentJsonContext.Default.BatchResultDto);
        var roundTrip = JsonNode.Parse(JsonSerializer.Serialize(value, AgentJsonContext.Default.BatchResultDto));

        Assert.True(JsonNode.DeepEquals(original, roundTrip), roundTrip?.ToJsonString());
    }

    private static JsonNode ContractOperation(string path)
    {
        var contractPath = Path.Combine(RepositoryPaths.FindRoot().FullName, "contracts", "openapi", "pc-sentinel.openapi.json");
        var contract = JsonNode.Parse(File.ReadAllText(contractPath))!;
        return contract["paths"]![path]!["post"]!;
    }
}
