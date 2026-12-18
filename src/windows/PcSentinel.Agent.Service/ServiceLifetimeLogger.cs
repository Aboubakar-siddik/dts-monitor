namespace PcSentinel.Agent.Service;

/// <summary>
/// Journalise le démarrage et l'arrêt du service. Aucune collecte n'est réalisée à ce stade.
/// </summary>
internal sealed partial class ServiceLifetimeLogger(ILogger<ServiceLifetimeLogger> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        LogStarted(logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        LogStopped(logger);
        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Service PC Sentinel Agent démarré (squelette, aucune collecte).")]
    private static partial void LogStarted(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Service PC Sentinel Agent arrêté.")]
    private static partial void LogStopped(ILogger logger);
}
