namespace PcSentinel.Agent.Application.Scheduling;

/// <summary>Issue de la dernière exécution d'un travail.</summary>
public enum JobOutcome
{
    /// <summary>Le travail n'a pas encore terminé d'exécution.</summary>
    NotRun,

    /// <summary>Exécution terminée.</summary>
    Succeeded,

    /// <summary>Exécution interrompue par une erreur.</summary>
    Failed,

    /// <summary>Délai maximal dépassé ; l'annulation a été prise en compte.</summary>
    TimedOut,

    /// <summary>Exécution annulée par l'arrêt du service.</summary>
    Cancelled,
}

/// <summary>État d'un travail, destiné aux diagnostics et à l'interface locale.</summary>
/// <param name="Name">Nom du travail.</param>
/// <param name="Interval">Intervalle en vigueur.</param>
/// <param name="NextRunIn">Délai avant la prochaine échéance.</param>
/// <param name="IsRunning">Une exécution est en cours.</param>
/// <param name="IsOverdue">L'exécution en cours dépasse son délai maximal sans s'être arrêtée.</param>
/// <param name="RunCount">Nombre d'exécutions démarrées.</param>
/// <param name="SkippedCount">Échéances non exécutées car l'exécution précédente n'était pas terminée.</param>
/// <param name="MissedSlots">Échéances dépassées sans rattrapage (veille, retard important).</param>
/// <param name="LastOutcome">Issue de la dernière exécution terminée.</param>
/// <param name="LastDetail">Résumé ou motif de la dernière exécution terminée.</param>
/// <param name="LastWarnings">Anomalies partielles de la dernière exécution terminée.</param>
/// <param name="LastDuration">Durée de la dernière exécution terminée.</param>
public sealed record JobStatus(
    string Name,
    TimeSpan Interval,
    TimeSpan NextRunIn,
    bool IsRunning,
    bool IsOverdue,
    long RunCount,
    long SkippedCount,
    long MissedSlots,
    JobOutcome LastOutcome,
    string? LastDetail,
    IReadOnlyList<string> LastWarnings,
    TimeSpan? LastDuration);

/// <summary>
/// Planificateur des travaux périodiques de l'agent.
/// <list type="bullet">
/// <item>Échéances calculées sur une horloge monotone (insensible aux changements d'heure) : prochaine échéance =
/// échéance précédente + intervalle, sans dérive due à la durée des exécutions.</item>
/// <item>Premier démarrage décalé de façon stable par installation (<see cref="ScheduleStagger"/>).</item>
/// <item>Aucun chevauchement : une échéance est ignorée si l'exécution précédente du même travail n'est pas terminée.</item>
/// <item>Pas de rattrapage en rafale : après une veille, une seule exécution, puis retour sur la grille.</item>
/// <item>Délai maximal par exécution ; un travail bloqué n'empêche pas les autres de s'exécuter.</item>
/// <item>Prise en compte immédiate d'un changement de politique.</item>
/// </list>
/// </summary>
public sealed class JobScheduler : IDisposable
{
    /// <summary>Attente maximale entre deux vérifications des échéances.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    /// <summary>Attente maximale de la fin des travaux en cours lors de l'arrêt.</summary>
    public static readonly TimeSpan ShutdownGrace = TimeSpan.FromSeconds(10);

    private readonly JobSlot[] _slots;
    private readonly CollectionPolicyHolder _policy;
    private readonly TimeProvider _timeProvider;
    private readonly long _origin;
    private readonly Lock _gate = new();
    private bool _policyChanged;
    private TaskCompletionSource _wake = NewSignal();

    /// <summary>Crée le planificateur.</summary>
    /// <param name="jobs">Travaux, de noms distincts.</param>
    /// <param name="policy">Politique de collecte en vigueur.</param>
    /// <param name="timeProvider">Horloge.</param>
    /// <param name="staggerSeed">Graine propre à l'installation pour l'étalement des démarrages.</param>
    public JobScheduler(IEnumerable<IScheduledJob> jobs, CollectionPolicyHolder policy, TimeProvider timeProvider, Guid staggerSeed)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var jobList = jobs.ToArray();
        if (jobList.Length == 0)
        {
            throw new ArgumentException("Au moins un travail est requis.", nameof(jobs));
        }

        if (jobList.Select(job => job.Name).Distinct(StringComparer.Ordinal).Count() != jobList.Length)
        {
            throw new ArgumentException("Chaque travail doit avoir un nom unique.", nameof(jobs));
        }

        _policy = policy;
        _timeProvider = timeProvider;
        _origin = timeProvider.GetTimestamp();

        var current = policy.Current;
        _slots = jobList
            .Select(job =>
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(job.Timeout, TimeSpan.Zero, nameof(jobs));
                var interval = ValidInterval(job, current);
                return new JobSlot(job, interval, ScheduleStagger.InitialDelay(staggerSeed, job.Name, interval));
            })
            .ToArray();

        policy.Changed += OnPolicyChanged;
    }

    private TimeSpan Now => _timeProvider.GetElapsedTime(_origin);

    /// <summary>Se désabonne des changements de politique (fin de session).</summary>
    public void Dispose() => _policy.Changed -= OnPolicyChanged;

    /// <summary>
    /// Démarre les travaux arrivés à échéance et calcule l'attente avant la prochaine vérification.
    /// </summary>
    /// <param name="stoppingToken">Arrêt du service, transmis aux travaux démarrés.</param>
    /// <returns>Attente avant le prochain appel, au plus <see cref="MaxWait"/>.</returns>
    public TimeSpan Tick(CancellationToken stoppingToken)
    {
        lock (_gate)
        {
            var now = Now;
            if (_policyChanged)
            {
                _policyChanged = false;
                ApplyPolicy(_policy.Current, now);
            }

            foreach (var slot in _slots)
            {
                if (now < slot.NextDue)
                {
                    continue;
                }

                if (slot.Running is { IsCompleted: false })
                {
                    slot.SkippedCount++;
                }
                else
                {
                    slot.RunCount++;
                    slot.LastDue = slot.NextDue;
                    slot.LastStart = now;
                    slot.Running = Task.Run(() => RunJobAsync(slot, stoppingToken), CancellationToken.None);
                }

                AdvanceAfter(slot, now);
            }

            var wait = _slots.Min(slot => slot.NextDue) - now;
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait > MaxWait ? MaxWait : wait;
        }
    }

    /// <summary>Exécute le planificateur jusqu'à l'arrêt, puis attend brièvement la fin des travaux en cours.</summary>
    /// <param name="stoppingToken">Arrêt du service.</param>
    /// <returns>Tâche de fond du planificateur.</returns>
    public async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                TaskCompletionSource wake;
                lock (_gate)
                {
                    wake = _wake = NewSignal();
                }

                var wait = Tick(stoppingToken);
                using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var delay = Task.Delay(wait, _timeProvider, delayCancellation.Token);
                await Task.WhenAny(delay, wake.Task).ConfigureAwait(false);
                await delayCancellation.CancelAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                await WhenIdleAsync().WaitAsync(ShutdownGrace, _timeProvider, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Un travail bloqué ne doit pas empêcher l'arrêt du service : l'état le signale (IsOverdue).
            }
        }
    }

    /// <summary>
    /// Avance l'échéance d'un travail à l'instant présent et réveille le planificateur (par exemple le signe de vie à la
    /// sortie de veille). Une exécution en cours n'est pas doublée : l'échéance est alors simplement ignorée.
    /// </summary>
    /// <param name="jobName">Nom du travail.</param>
    /// <returns><see langword="true"/> si le travail existe dans cette session.</returns>
    public bool RequestRun(string jobName)
    {
        TaskCompletionSource wake;
        lock (_gate)
        {
            var slot = _slots.FirstOrDefault(candidate => string.Equals(candidate.Job.Name, jobName, StringComparison.Ordinal));
            if (slot is null)
            {
                return false;
            }

            var now = Now;
            if (slot.NextDue > now)
            {
                slot.NextDue = now;
            }

            wake = _wake;
        }

        wake.TrySetResult();
        return true;
    }

    /// <summary>Attend la fin des exécutions en cours.</summary>
    /// <returns>Tâche terminée lorsque plus aucun travail ne s'exécute.</returns>
    public Task WhenIdleAsync()
    {
        lock (_gate)
        {
            return Task.WhenAll(_slots.Where(slot => slot.Running is not null).Select(slot => slot.Running!));
        }
    }

    /// <summary>Retourne l'état de chaque travail.</summary>
    /// <returns>États, dans l'ordre de déclaration des travaux.</returns>
    public IReadOnlyList<JobStatus> GetStatus()
    {
        lock (_gate)
        {
            var now = Now;
            return _slots
                .Select(slot =>
                {
                    var running = slot.Running is { IsCompleted: false };
                    var nextRunIn = slot.NextDue - now;
                    return new JobStatus(
                        slot.Job.Name,
                        slot.Interval,
                        nextRunIn < TimeSpan.Zero ? TimeSpan.Zero : nextRunIn,
                        running,
                        running && now - slot.LastStart > slot.Job.Timeout,
                        slot.RunCount,
                        slot.SkippedCount,
                        slot.MissedSlots,
                        slot.LastOutcome,
                        slot.LastDetail,
                        slot.LastWarnings,
                        slot.LastDuration);
                })
                .ToArray();
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static TimeSpan ValidInterval(IScheduledJob job, Domain.Policies.CollectionPolicy policy)
    {
        var interval = job.IntervalFor(policy);
        if (interval <= TimeSpan.Zero)
        {
            throw new InvalidOperationException($"Le travail {job.Name} a fourni un intervalle non positif.");
        }

        return interval;
    }

    private static void AdvanceAfter(JobSlot slot, TimeSpan now)
    {
        var next = slot.NextDue + slot.Interval;
        if (next <= now)
        {
            var slotsBehind = (now - slot.NextDue).Ticks / slot.Interval.Ticks + 1;
            slot.MissedSlots += slotsBehind - 1;
            next = slot.NextDue + TimeSpan.FromTicks(slotsBehind * slot.Interval.Ticks);
        }

        slot.NextDue = next;
    }

    private void ApplyPolicy(Domain.Policies.CollectionPolicy policy, TimeSpan now)
    {
        foreach (var slot in _slots)
        {
            var interval = ValidInterval(slot.Job, policy);
            if (interval == slot.Interval)
            {
                continue;
            }

            slot.Interval = interval;
            if (slot.LastDue is { } lastDue)
            {
                var next = lastDue + interval;
                slot.NextDue = next > now ? next : now;
            }
            else if (slot.NextDue > now + interval)
            {
                slot.NextDue = now + interval;
            }
        }
    }

    private void OnPolicyChanged(object? sender, Domain.Policies.CollectionPolicy policy)
    {
        TaskCompletionSource wake;
        lock (_gate)
        {
            _policyChanged = true;
            wake = _wake;
        }

        wake.TrySetResult();
    }

    private async Task RunJobAsync(JobSlot slot, CancellationToken stoppingToken)
    {
        var started = _timeProvider.GetTimestamp();
        JobOutcome outcome;
        string? detail;
        IReadOnlyList<string> warnings = [];

        using var timeout = new CancellationTokenSource(slot.Job.Timeout, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, stoppingToken);
        try
        {
            var report = await slot.Job.ExecuteAsync(linked.Token).ConfigureAwait(false);
            outcome = JobOutcome.Succeeded;
            detail = report.Summary;
            warnings = report.Warnings;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            outcome = JobOutcome.Cancelled;
            detail = "Arrêt demandé.";
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            outcome = JobOutcome.TimedOut;
            detail = $"Délai maximal de {slot.Job.Timeout.TotalSeconds:0.###} s dépassé.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            outcome = JobOutcome.Failed;
            detail = $"Échec : {exception.GetType().Name}.";
        }

        lock (_gate)
        {
            slot.LastOutcome = outcome;
            slot.LastDetail = detail;
            slot.LastWarnings = warnings;
            slot.LastDuration = _timeProvider.GetElapsedTime(started);
        }
    }

    private sealed class JobSlot(IScheduledJob job, TimeSpan interval, TimeSpan firstDue)
    {
        public IScheduledJob Job { get; } = job;

        public TimeSpan Interval { get; set; } = interval;

        public TimeSpan NextDue { get; set; } = firstDue;

        public TimeSpan? LastDue { get; set; }

        public TimeSpan LastStart { get; set; }

        public Task? Running { get; set; }

        public long RunCount { get; set; }

        public long SkippedCount { get; set; }

        public long MissedSlots { get; set; }

        public JobOutcome LastOutcome { get; set; }

        public string? LastDetail { get; set; }

        public IReadOnlyList<string> LastWarnings { get; set; } = [];

        public TimeSpan? LastDuration { get; set; }
    }
}
