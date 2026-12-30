using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Server.Common;

namespace DtsMonitor.Server.Host.Tests;

[Trait("Category", "Windows")]
public sealed class HostTests : IDisposable
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string Ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dts-server-tests", Guid.NewGuid().ToString("N"));
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    public HostTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void La_temporisation_double_jusqu_au_plafond()
    {
        var backoff = RestartBackoff.Default;

        Assert.Equal(TimeSpan.FromSeconds(5), backoff.DelayFor(1));
        Assert.Equal(TimeSpan.FromSeconds(10), backoff.DelayFor(2));
        Assert.Equal(TimeSpan.FromSeconds(160), backoff.DelayFor(6));
        Assert.Equal(TimeSpan.FromMinutes(5), backoff.DelayFor(7));
        Assert.Equal(TimeSpan.FromMinutes(5), backoff.DelayFor(500));
    }

    [Fact]
    public void Le_journal_change_de_fichier_chaque_jour_et_supprime_les_fichiers_de_plus_de_14_jours()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "edge-2026-11-01.log"), "ancien");
        File.WriteAllText(Path.Combine(_directory, "edge-2026-11-20.log"), "récent");

        using (var log = new DailyLogWriter(_directory, time))
        {
            log.Write("hôte", "premier \u001b[32mjour\u001b[39m");
            time.Advance(TimeSpan.FromDays(1));
            log.Write("serveur", "deuxième jour");
        }

        Assert.False(File.Exists(Path.Combine(_directory, "edge-2026-11-01.log")));
        Assert.True(File.Exists(Path.Combine(_directory, "edge-2026-11-20.log")));
        Assert.Equal("2026-12-01 10:00:00.000 [hôte] premier jour", File.ReadAllText(Path.Combine(_directory, "edge-2026-12-01.log")).TrimEnd());
        Assert.EndsWith("[serveur] deuxième jour", File.ReadAllText(Path.Combine(_directory, "edge-2026-12-02.log")).TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void Le_lancement_exige_une_installation_complete_et_une_configuration()
    {
        var options = Options();
        var factory = new EdgeLaunchFactory(options);
        Assert.Contains("Installation incomplète", Assert.Throws<HostConfigurationException>(factory.Create).Message, StringComparison.Ordinal);

        Directory.CreateDirectory(Path.GetDirectoryName(options.NodePath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(options.ScriptPath)!);
        File.WriteAllText(options.NodePath, string.Empty);
        File.WriteAllText(options.ScriptPath, string.Empty);
        Assert.Contains("non configuré", Assert.Throws<HostConfigurationException>(factory.Create).Message, StringComparison.Ordinal);

        EdgeConfigStore.Save(new EdgePaths(options.DataDirectory), CommonTests.Sample());
        var launch = factory.Create();

        Assert.Equal(options.NodePath, launch.FileName);
        Assert.Equal([options.ScriptPath], launch.Arguments);
        Assert.Equal("owner-secret", launch.Environment["DTS_MONITOR_DB_OWNER_PASSWORD"]);
        Assert.Equal("app-secret", launch.Environment["DTS_MONITOR_DB_APP_PASSWORD"]);
        Assert.Equal("1", launch.Environment["DTS_MONITOR_EDGE_STOP_ON_STDIN_CLOSE"]);
        Assert.Equal(options.DataDirectory, launch.Environment["DTS_MONITOR_EDGE_DATA_DIR"]);
    }

    [Fact]
    public async Task L_arret_ferme_l_entree_standard_et_le_serveur_s_arrete_proprement()
    {
        using var log = new DailyLogWriter(_directory, TimeProvider.System);
        var supervisor = new ProcessSupervisor(log, TimeProvider.System, TimeSpan.FromSeconds(15), RestartBackoff.Default);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellation);

        // Imite le serveur : « sort » lit l'entrée standard jusqu'à sa fermeture, puis se termine avec le code 0.
        var run = supervisor.RunOnceAsync(Launch(Cmd, "/d", "/c", "echo pret& sort > nul"), stop.Token);
        await WaitForLogAsync("pret", run);
        await stop.CancelAsync();

        Assert.Equal(0, await run);
        Assert.Contains("Serveur arrêté proprement.", ReadLog(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_serveur_qui_ne_s_arrete_pas_est_arrete_de_force_apres_le_delai_de_grace()
    {
        using var log = new DailyLogWriter(_directory, TimeProvider.System);
        var supervisor = new ProcessSupervisor(log, TimeProvider.System, TimeSpan.FromSeconds(1), RestartBackoff.Default);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellation);

        // « ping » ignore la fermeture de son entrée standard : il faut l'arrêter de force.
        var run = supervisor.RunOnceAsync(Launch(Ping, "-n", "120", "127.0.0.1"), stop.Token);
        await WaitForLogAsync("127.0.0.1", run);
        var watch = Stopwatch.StartNew();
        await stop.CancelAsync();
        await run;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20));
        Assert.Contains("arrêt forcé", ReadLog(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_arret_anormal_est_journalise_puis_le_serveur_est_relance()
    {
        using var log = new DailyLogWriter(_directory, TimeProvider.System);
        var backoff = new RestartBackoff(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(10));
        var supervisor = new ProcessSupervisor(log, TimeProvider.System, TimeSpan.FromSeconds(5), backoff);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellation);
        var launches = 0;

        var run = supervisor.RunAsync(
            () =>
            {
                if (Interlocked.Increment(ref launches) == 3)
                {
                    stop.CancelAfter(TimeSpan.FromSeconds(3));
                }

                return Launch(Cmd, "/c", "echo incident & exit 3");
            },
            stop.Token);
        await run;

        Assert.True(supervisor.Launches >= 3);
        var text = ReadLog();
        Assert.Contains("[serveur] incident", text, StringComparison.Ordinal);
        Assert.Contains("Le serveur s'est arrêté de lui-même (code 3) ; redémarrage dans 0.1 s.", text, StringComparison.Ordinal);
        Assert.Contains("redémarrage dans 0.2 s.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sans_configuration_le_service_attend_sans_lancer_de_processus()
    {
        using var log = new DailyLogWriter(_directory, TimeProvider.System);
        var supervisor = new ProcessSupervisor(log, TimeProvider.System, TimeSpan.FromSeconds(5), RestartBackoff.Default) { ConfigurationRetry = TimeSpan.FromMilliseconds(50) };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellation);
        stop.CancelAfter(TimeSpan.FromMilliseconds(400));

        await supervisor.RunAsync(() => throw new HostConfigurationException("Serveur non configuré : test."), stop.Token);

        Assert.Equal(0, supervisor.Launches);
        Assert.Contains("Serveur non configuré : test.", ReadLog(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_fermeture_de_l_objet_de_travail_arrete_le_processus_et_ses_descendants()
    {
        var start = new ProcessStartInfo(Ping) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "-n", "120", "127.0.0.1" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var job = JobObject.Create();
        Assert.True(job.Assign(process));

        job.Dispose();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(timeout.Token);

        Assert.True(process.HasExited);
    }

    private EdgeHostOptions Options() => new()
    {
        InstallDirectory = Path.Combine(_directory, "install"),
        DataDirectory = Path.Combine(_directory, "data"),
    };

    private ChildLaunch Launch(string fileName, params string[] arguments) =>
        new(fileName, arguments, _directory, new Dictionary<string, string> { ["PCS_TEST"] = "1" });

    private string ReadLog()
    {
        var file = Directory.GetFiles(_directory, "edge-*.log").Single();
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private async Task WaitForLogAsync(string text, Task run)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (run.IsCompleted)
            {
                await run;
                throw new InvalidOperationException($"Processus terminé avant « {text} » : {ReadLog()}");
            }

            if (Directory.Exists(_directory) && Directory.GetFiles(_directory, "edge-*.log").Length == 1 && ReadLog().Contains(text, StringComparison.Ordinal))
            {
                return;
            }

            await Task.Delay(100, _cancellation);
        }

        throw new TimeoutException($"« {text} » absent du journal.");
    }
}
