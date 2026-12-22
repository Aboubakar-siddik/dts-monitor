using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace PcSentinel.Server.Host;

/// <summary>
/// Supervise le processus du serveur (G3) : lancement dans un objet de travail, sorties copiées dans le journal,
/// redémarrage temporisé après un arrêt anormal, arrêt propre par fermeture de l'entrée standard puis forcé après
/// le délai de grâce.
/// </summary>
/// <param name="log">Journal.</param>
/// <param name="time">Horloge.</param>
/// <param name="gracePeriod">Délai d'arrêt propre.</param>
/// <param name="backoff">Temporisation des redémarrages.</param>
internal sealed class ProcessSupervisor(DailyLogWriter log, TimeProvider time, TimeSpan gracePeriod, RestartBackoff backoff)
{
    /// <summary>Délai avant nouvelle tentative quand la configuration manque.</summary>
    public TimeSpan ConfigurationRetry { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Nombre de lancements effectués (diagnostic et tests).</summary>
    public int Launches { get; private set; }

    /// <summary>Exécute la supervision jusqu'à l'arrêt demandé.</summary>
    /// <param name="launchFactory">Prépare chaque lancement.</param>
    /// <param name="stopping">Arrêt du service.</param>
    /// <returns>Tâche.</returns>
    public async Task RunAsync(Func<ChildLaunch> launchFactory, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(launchFactory);
        var failures = 0;
        while (!stopping.IsCancellationRequested)
        {
            ChildLaunch launch;
            try
            {
                launch = launchFactory();
            }
            catch (HostConfigurationException exception)
            {
                log.Write("hôte", exception.Message);
                if (!await WaitAsync(ConfigurationRetry, stopping).ConfigureAwait(false))
                {
                    return;
                }

                continue;
            }

            var started = time.GetUtcNow();
            int exitCode;
            try
            {
                exitCode = await RunOnceAsync(launch, stopping).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                log.Write("hôte", $"Lancement du serveur impossible : {exception.Message}");
                exitCode = -1;
            }

            if (stopping.IsCancellationRequested)
            {
                return;
            }

            failures = time.GetUtcNow() - started >= backoff.StableRun ? 1 : failures + 1;
            var delay = backoff.DelayFor(failures);
            log.Write("hôte", string.Create(CultureInfo.InvariantCulture, $"Le serveur s'est arrêté de lui-même (code {exitCode}) ; redémarrage dans {delay.TotalSeconds:0.#} s."));
            if (!await WaitAsync(delay, stopping).ConfigureAwait(false))
            {
                return;
            }
        }
    }

    /// <summary>Lance le processus une fois et attend sa fin, ou l'arrête si le service s'arrête.</summary>
    /// <param name="launch">Processus à lancer.</param>
    /// <param name="stopping">Arrêt du service.</param>
    /// <returns>Code de sortie.</returns>
    internal async Task<int> RunOnceAsync(ChildLaunch launch, CancellationToken stopping)
    {
        var startInfo = new ProcessStartInfo(launch.FileName)
        {
            WorkingDirectory = launch.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in launch.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in launch.Environment)
        {
            startInfo.Environment[name] = value;
        }

        using var job = JobObject.Create();
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Processus non démarré.");
        Launches++;
        job.Assign(process);
        process.OutputDataReceived += (_, line) => WriteLine("serveur", line.Data);
        process.ErrorDataReceived += (_, line) => WriteLine("serveur", line.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        log.Write("hôte", string.Create(CultureInfo.InvariantCulture, $"Serveur démarré (processus {process.Id})."));

        try
        {
            await process.WaitForExitAsync(stopping).ConfigureAwait(false);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return await StopAsync(process).ConfigureAwait(false);
        }
    }

    private async Task<int> StopAsync(Process process)
    {
        log.Write("hôte", "Arrêt demandé : fermeture de l'entrée standard du serveur.");
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Le processus s'est déjà terminé.
        }

        using var grace = new CancellationTokenSource(gracePeriod, time);
        try
        {
            await process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
            log.Write("hôte", "Serveur arrêté proprement.");
        }
        catch (OperationCanceledException)
        {
            log.Write("hôte", string.Create(CultureInfo.InvariantCulture, $"Serveur toujours actif après {gracePeriod.TotalSeconds:0} s : arrêt forcé."));
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return process.ExitCode;
    }

    private void WriteLine(string source, string? line)
    {
        if (!string.IsNullOrEmpty(line))
        {
            log.Write(source, line);
        }
    }

    private async Task<bool> WaitAsync(TimeSpan delay, CancellationToken stopping)
    {
        try
        {
            await Task.Delay(delay, time, stopping).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
