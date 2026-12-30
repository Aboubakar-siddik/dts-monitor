namespace DtsMonitor.Server.Host;

/// <summary>
/// Délai avant redémarrage du serveur après un arrêt anormal : doublé à chaque échec consécutif (5 s, 10 s, 20 s…),
/// plafonné à 5 min ; remis à zéro après 10 min de fonctionnement continu.
/// </summary>
/// <param name="Initial">Premier délai.</param>
/// <param name="Maximum">Délai maximal.</param>
/// <param name="StableRun">Durée de fonctionnement qui remet le compteur à zéro.</param>
internal sealed record RestartBackoff(TimeSpan Initial, TimeSpan Maximum, TimeSpan StableRun)
{
    /// <summary>Valeurs du service.</summary>
    public static RestartBackoff Default { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10));

    /// <summary>Délai pour un nombre d'échecs consécutifs.</summary>
    /// <param name="consecutiveFailures">Échecs consécutifs, au moins 1.</param>
    /// <returns>Délai.</returns>
    public TimeSpan DelayFor(int consecutiveFailures)
    {
        var exponent = Math.Clamp(consecutiveFailures - 1, 0, 30);
        var delay = Initial * Math.Pow(2, exponent);
        return delay > Maximum ? Maximum : delay;
    }
}
