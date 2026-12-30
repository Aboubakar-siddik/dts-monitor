using Microsoft.Extensions.Options;
using DtsMonitor.Server.Common;

namespace DtsMonitor.Server.Host;

/// <summary>Service hôte : journal quotidien et supervision du serveur Node jusqu'à l'arrêt du service.</summary>
/// <param name="options">Emplacements.</param>
/// <param name="time">Horloge.</param>
/// <param name="logger">Journal des événements Windows (démarrage, arrêt, erreurs graves).</param>
internal sealed partial class EdgeHostWorker(IOptions<EdgeHostOptions> options, TimeProvider time, ILogger<EdgeHostWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        using var log = new DailyLogWriter(new EdgePaths(settings.DataDirectory).LogsDirectory, time);
        log.Write("hôte", $"Service {EdgeServiceInfo.ServiceName} démarré ; installation {settings.InstallDirectory}.");
        LogStarted(logger, settings.InstallDirectory);
        var supervisor = new ProcessSupervisor(log, time, settings.GracePeriod, RestartBackoff.Default);
        await supervisor.RunAsync(new EdgeLaunchFactory(settings).Create, stoppingToken).ConfigureAwait(false);
        log.Write("hôte", "Service arrêté.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Service du serveur local démarré (installation {InstallDirectory}).")]
    private static partial void LogStarted(ILogger logger, string installDirectory);
}
