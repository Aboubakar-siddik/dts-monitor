using DtsMonitor.Agent.Application.Hosting;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Service;

/// <summary>
/// Relaie les événements d'alimentation de Windows vers la session de l'agent (ADR 0014, P2) : annonce de veille ou
/// d'arrêt dans un délai très court, puis signe de vie avancé à la sortie de veille.
/// </summary>
/// <param name="supervisor">Superviseur courant, ou <see langword="null"/> tant que le service démarre.</param>
/// <param name="timeProvider">Horloge.</param>
/// <param name="logger">Journal.</param>
internal sealed partial class PowerEventRelay(Func<AgentSupervisor?> supervisor, TimeProvider timeProvider, ILogger logger)
{
    /// <summary>Délai laissé à l'annonce : Windows n'attend que quelques secondes avant la veille.</summary>
    public static readonly TimeSpan AnnouncementTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Attente avant le signe de vie de réveil, le temps que le réseau se rétablisse.</summary>
    public static readonly TimeSpan ResumeDelay = TimeSpan.FromSeconds(5);

    /// <summary>Annonce la veille ou l'arrêt ; bloque au plus <see cref="AnnouncementTimeout"/>.</summary>
    /// <param name="powerEvent">Événement.</param>
    /// <returns><see langword="true"/> si le serveur a confirmé l'annonce.</returns>
    public bool Announce(PowerEventName powerEvent)
    {
        var current = supervisor();
        if (current is null)
        {
            return false;
        }

        using var timeout = new CancellationTokenSource(AnnouncementTimeout, timeProvider);
        bool confirmed;
        try
        {
            confirmed = current.AnnouncePowerEventAsync(powerEvent, timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            confirmed = false;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException)
        {
            confirmed = false;
        }

        if (confirmed)
        {
            LogAnnounced(logger, powerEvent);
        }
        else
        {
            LogNotAnnounced(logger, powerEvent);
        }

        return confirmed;
    }

    /// <summary>Sortie de veille : signe de vie demandé après <see cref="ResumeDelay"/>.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche terminée une fois la demande faite.</returns>
    public async Task ResumedAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(ResumeDelay, timeProvider, cancellationToken).ConfigureAwait(false);
        var requested = supervisor()?.RequestHeartbeat() ?? false;
        LogResumed(logger, requested);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Annonce « {PowerEvent} » transmise au serveur local.")]
    private static partial void LogAnnounced(ILogger logger, PowerEventName powerEvent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Annonce « {PowerEvent} » non transmise (serveur injoignable ou délai dépassé) : le poste apparaîtra hors ligne.")]
    private static partial void LogNotAnnounced(ILogger logger, PowerEventName powerEvent);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sortie de veille : signe de vie demandé = {Requested}.")]
    private static partial void LogResumed(ILogger logger, bool requested);
}
