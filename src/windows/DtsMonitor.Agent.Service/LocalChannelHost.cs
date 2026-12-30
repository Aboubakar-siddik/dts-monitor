using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Service;

/// <summary>Expose le canal local dès le démarrage, y compris si le stockage est indisponible (pour l'afficher).</summary>
internal sealed partial class LocalChannelHost(AgentRuntimeHolder holder, TimeProvider timeProvider, ILogger<LocalChannelHost> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var handler = new AgentLocalChannelHandler(holder, timeProvider);
        var server = new LocalChannelServer(handler.HandleAsync, onError: exception => LogRequestFailed(logger, exception.GetType().Name, exception));
        LogListening(logger, LocalChannelProtocol.PipeName);
        try
        {
            await server.RunAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Arrêt du service.
        }
    }

    [LoggerMessage(EventId = 41, Level = LogLevel.Warning, Message = "Canal local : requête en échec ({Error}).")]
    private static partial void LogRequestFailed(ILogger logger, string error, Exception exception);

    [LoggerMessage(EventId = 40, Level = LogLevel.Information, Message = "Canal local ouvert : {PipeName}.")]
    private static partial void LogListening(ILogger logger, string pipeName);
}
