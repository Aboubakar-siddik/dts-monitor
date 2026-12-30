namespace DtsMonitor.Agent.Domain.Delivery;

/// <summary>
/// Calcule le délai avant un nouvel envoi : croissance exponentielle plafonnée, part aléatoire pour éviter
/// que tous les postes d'un site réessaient en même temps, et respect du délai demandé par le serveur.
/// </summary>
public sealed class RetryPolicy
{
    private static readonly TimeSpan MaximumServerDelay = TimeSpan.FromDays(1);
    private readonly Func<double> _random;

    /// <summary>Crée une politique de nouvelles tentatives.</summary>
    /// <param name="baseDelay">Délai de la première nouvelle tentative, avant part aléatoire.</param>
    /// <param name="maxDelay">Délai maximal calculé.</param>
    /// <param name="random">Source aléatoire retournant une valeur dans [0, 1).</param>
    public RetryPolicy(TimeSpan baseDelay, TimeSpan maxDelay, Func<double> random)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(baseDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDelay, baseDelay);
        BaseDelay = baseDelay;
        MaxDelay = maxDelay;
        _random = random;
    }

    /// <summary>Délai de base.</summary>
    public TimeSpan BaseDelay { get; }

    /// <summary>Délai maximal calculé.</summary>
    public TimeSpan MaxDelay { get; }

    /// <summary>Politique proposée : 5 secondes initiales, 15 minutes au maximum.</summary>
    /// <param name="random">Source aléatoire retournant une valeur dans [0, 1).</param>
    /// <returns>Politique par défaut.</returns>
    public static RetryPolicy CreateDefault(Func<double> random) => new(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15), random);

    /// <summary>Calcule le délai avant la prochaine tentative.</summary>
    /// <param name="attempt">Numéro de la tentative qui vient d'échouer (1 pour la première).</param>
    /// <param name="serverRetryAfter">Délai minimal demandé par le serveur, le cas échéant.</param>
    /// <returns>Délai à respecter.</returns>
    public TimeSpan NextDelay(int attempt, TimeSpan? serverRetryAfter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        var sample = _random();
        if (sample is < 0 or >= 1 || double.IsNaN(sample))
        {
            throw new InvalidOperationException("La source aléatoire doit retourner une valeur dans [0, 1).");
        }

        var exponent = Math.Min(attempt - 1, 30);
        var exponential = Math.Min(MaxDelay.TotalMilliseconds, BaseDelay.TotalMilliseconds * Math.Pow(2, exponent));
        var delay = TimeSpan.FromMilliseconds(exponential * (0.5 + (0.5 * sample)));

        if (serverRetryAfter is { } requested)
        {
            var bounded = requested > MaximumServerDelay ? MaximumServerDelay : requested;
            if (bounded > delay)
            {
                delay = bounded;
            }
        }

        return delay;
    }
}
