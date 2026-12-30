using System.Diagnostics;
using DtsMonitor.Server.Common;

namespace DtsMonitor.Server.Host.Tests;

/// <summary>
/// Service hôte avec le vrai serveur : Node embarqué du paquet (<c>artifacts/edge-payload</c>, produit par
/// <c>tools/edge/prepare-edge-payload.mjs</c>) et base PostgreSQL de développement (<c>.env</c>). Ignoré sinon.
/// </summary>
[Trait("Category", "EndToEnd")]
public sealed class RealServerTests : IDisposable
{
    private const string Schema = "edge_host_test";
    private readonly string _root = FindRoot();
    private readonly string _data = Path.Combine(Path.GetTempPath(), "dts-server-tests", Guid.NewGuid().ToString("N"));
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public async Task Le_service_hote_demarre_le_vrai_serveur_puis_l_arrete_proprement()
    {
        var payload = Path.Combine(_root, "artifacts", "edge-payload");
        var environment = ReadDotEnv(Path.Combine(_root, ".env"));
        Assert.SkipUnless(File.Exists(Path.Combine(payload, "node", "node.exe")), "Paquet du serveur absent (tools/edge/prepare-edge-payload.mjs).");
        Assert.SkipUnless(environment.ContainsKey("DTS_MONITOR_DB_APP_PASSWORD"), "Base de développement non configurée (.env).");

        var paths = new EdgePaths(_data);
        EdgeConfigStore.Save(paths, new EdgeConfig(
            new EdgeDatabaseConfig(
                "127.0.0.1",
                int.Parse(environment.GetValueOrDefault("DTS_MONITOR_DB_LOCAL_PORT", "5432"), System.Globalization.CultureInfo.InvariantCulture),
                environment.GetValueOrDefault("DTS_MONITOR_DB_NAME", "dts_monitor_dev"),
                Schema,
                new EdgeDatabaseRole(environment.GetValueOrDefault("DTS_MONITOR_DB_OWNER_USER", "dts_monitor_owner"), MachineSecretProtector.Protect(environment["DTS_MONITOR_DB_OWNER_PASSWORD"])),
                new EdgeDatabaseRole(environment.GetValueOrDefault("DTS_MONITOR_DB_APP_USER", "dts_monitor_app"), MachineSecretProtector.Protect(environment["DTS_MONITOR_DB_APP_PASSWORD"]))),
            new EdgeAgentEndpoint("127.0.0.1", 0),
            new EdgeAdminEndpoint(0)));

        var options = new EdgeHostOptions { InstallDirectory = payload, DataDirectory = _data };
        using var log = new DailyLogWriter(paths.LogsDirectory, TimeProvider.System);
        var supervisor = new ProcessSupervisor(log, TimeProvider.System, TimeSpan.FromSeconds(15), RestartBackoff.Default);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellation);
        try
        {
            var run = supervisor.RunOnceAsync(new EdgeLaunchFactory(options).Create(), stop.Token);
            await WaitForAsync(paths, "Empreinte de l'autorité locale", run);
            Assert.True(File.Exists(paths.AdminTokenFile));
            Assert.True(File.Exists(Path.Combine(paths.PkiDirectory, "ca.key.pem")));

            await stop.CancelAsync();
            Assert.Equal(0, await run);
            var text = ReadLog(paths);
            Assert.Contains("Arrêt demandé (fermeture de l’entrée standard)", text, StringComparison.Ordinal);
            Assert.Contains("Serveur arrêté proprement.", text, StringComparison.Ordinal);
            Assert.DoesNotContain(environment["DTS_MONITOR_DB_APP_PASSWORD"], text, StringComparison.Ordinal);
        }
        finally
        {
            DropSchema(payload, environment);
        }
    }

    private static async Task WaitForAsync(EdgePaths paths, string text, Task run)
    {
        // Démarrage de Node (NestJS, contrat, autorité, migrations) : jusqu'à 2 min quand toute la suite tourne en parallèle.
        for (var attempt = 0; attempt < 1200; attempt++)
        {
            if (run.IsCompleted)
            {
                await run;
                throw new InvalidOperationException("Serveur arrêté au démarrage : " + ReadLog(paths));
            }

            if (Directory.Exists(paths.LogsDirectory) && ReadLog(paths).Contains(text, StringComparison.Ordinal))
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Serveur non démarré : " + ReadLog(paths));
    }

    private static string ReadLog(EdgePaths paths)
    {
        var file = Directory.GetFiles(paths.LogsDirectory, "edge-*.log").SingleOrDefault();
        if (file is null)
        {
            return string.Empty;
        }

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static void DropSchema(string payload, Dictionary<string, string> environment)
    {
        var start = new ProcessStartInfo(Path.Combine(payload, "node", "node.exe"))
        {
            WorkingDirectory = Path.Combine(payload, "app"),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add($$"""
            const { Client } = require('pg');
            const c = new Client({ host: '127.0.0.1', port: Number(process.env.DTS_PORT), database: process.env.DTS_DB, user: process.env.DTS_USER, password: process.env.DTS_PASSWORD });
            c.connect().then(() => c.query('DROP SCHEMA IF EXISTS {{Schema}} CASCADE')).then(() => c.end());
            """);
        start.Environment["DTS_PORT"] = environment.GetValueOrDefault("DTS_MONITOR_DB_LOCAL_PORT", "5432");
        start.Environment["DTS_DB"] = environment.GetValueOrDefault("DTS_MONITOR_DB_NAME", "dts_monitor_dev");
        start.Environment["DTS_PASSWORD"] = environment["DTS_MONITOR_DB_OWNER_PASSWORD"];
        start.Environment["DTS_USER"] = environment.GetValueOrDefault("DTS_MONITOR_DB_OWNER_USER", "dts_monitor_owner");
        using var process = Process.Start(start)!;
        process.WaitForExit(30_000);
    }

    private static Dictionary<string, string> ReadDotEnv(string path) =>
        File.Exists(path)
            ? File.ReadAllLines(path)
                .Where(line => line.Contains('=', StringComparison.Ordinal) && !line.TrimStart().StartsWith('#'))
                .Select(line => line.Split('=', 2))
                .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.Ordinal)
            : [];

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
