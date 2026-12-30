using System.Security.Cryptography;
using System.Text.Json;
using DtsMonitor.Server.Common;

namespace DtsMonitor.Server.Host.Tests;

public sealed class CommonTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dts-server-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Un_secret_chiffre_pour_la_machine_se_dechiffre_et_n_apparait_pas_en_clair()
    {
        var protectedSecret = MachineSecretProtector.Protect("motDePasse-Très-Secret");

        Assert.DoesNotContain("motDePasse", protectedSecret, StringComparison.Ordinal);
        Assert.Equal("motDePasse-Très-Secret", MachineSecretProtector.Unprotect(protectedSecret));
    }

    [Fact]
    public void Un_secret_altere_ou_illisible_est_refuse()
    {
        var bytes = Convert.FromBase64String(MachineSecretProtector.Protect("secret"));
        bytes[^1] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => MachineSecretProtector.Unprotect(Convert.ToBase64String(bytes)));
        Assert.ThrowsAny<CryptographicException>(() => MachineSecretProtector.Unprotect("pas du base64 !"));
    }

    [Fact]
    public void La_configuration_s_ecrit_avec_les_noms_attendus_par_le_serveur_Node_et_se_relit()
    {
        var paths = new EdgePaths(_directory);
        var config = Sample();

        Assert.Null(EdgeConfigStore.Load(paths));
        EdgeConfigStore.Save(paths, config);

        Assert.Equal(config, EdgeConfigStore.Load(paths));
        using var json = JsonDocument.Parse(File.ReadAllText(paths.ConfigFile));
        var database = json.RootElement.GetProperty("database");
        Assert.Equal("dts_monitor_edge", database.GetProperty("name").GetString());
        Assert.Equal("pcs_edge_owner", database.GetProperty("owner").GetProperty("user").GetString());
        Assert.False(database.GetProperty("owner").TryGetProperty("password", out _));
        Assert.Equal(8443, json.RootElement.GetProperty("agentEndpoint").GetProperty("port").GetInt32());
        Assert.Equal(8444, json.RootElement.GetProperty("adminEndpoint").GetProperty("port").GetInt32());
        Assert.False(json.RootElement.TryGetProperty("retentionDays", out _));
    }

    [Fact]
    public void La_conservation_des_mesures_s_ecrit_au_niveau_racine_et_ses_bornes_sont_verifiees()
    {
        var paths = new EdgePaths(_directory);
        EdgeConfigStore.Save(paths, Sample() with { RetentionDays = 14 });

        using (var json = JsonDocument.Parse(File.ReadAllText(paths.ConfigFile)))
        {
            Assert.Equal(14, json.RootElement.GetProperty("retentionDays").GetInt32());
        }

        Assert.Equal(14, EdgeConfigStore.Load(paths)!.RetentionDays);
        EdgeConfigStore.Save(paths, Sample() with { RetentionDays = 6 });
        Assert.Throws<InvalidDataException>(() => EdgeConfigStore.Load(paths));
        EdgeConfigStore.Save(paths, Sample() with { RetentionDays = 31 });
        Assert.Throws<InvalidDataException>(() => EdgeConfigStore.Load(paths));
    }

    [Fact]
    public void Une_configuration_illisible_ou_incomplete_est_signalee()
    {
        var paths = new EdgePaths(_directory);
        Directory.CreateDirectory(_directory);
        File.WriteAllText(paths.ConfigFile, "{ invalide");
        Assert.Throws<InvalidDataException>(() => EdgeConfigStore.Load(paths));

        File.WriteAllText(paths.ConfigFile, "{\"database\": null}");
        Assert.Throws<InvalidDataException>(() => EdgeConfigStore.Load(paths));
    }

    internal static EdgeConfig Sample() => new(
        new EdgeDatabaseConfig(
            "127.0.0.1",
            5432,
            "dts_monitor_edge",
            "edge",
            new EdgeDatabaseRole("pcs_edge_owner", MachineSecretProtector.Protect("owner-secret")),
            new EdgeDatabaseRole("pcs_edge_app", MachineSecretProtector.Protect("app-secret"))),
        new EdgeAgentEndpoint("0.0.0.0", EdgeServiceInfo.DefaultAgentPort),
        new EdgeAdminEndpoint(EdgeServiceInfo.DefaultAdminPort));
}
