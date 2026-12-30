using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Application.Tests;

public sealed class JobSchedulerTests
{
    private static readonly Guid Seed = Guid.Parse("6f1b7c0e-2d4a-4c55-9a51-0b8e2f7d3c11");
    private static readonly TimeSpan Minute = TimeSpan.FromSeconds(60);

    private readonly FakeTimeProvider _time = new(Contexts.Moment);
    private readonly CancellationToken _stop = TestContext.Current.CancellationToken;

    private JobScheduler Create(CollectionPolicyHolder? policy = null, params TestJob[] jobs) =>
        new(jobs, policy ?? new CollectionPolicyHolder(), _time, Seed);

    private static TimeSpan FirstDue(string name, TimeSpan interval) => ScheduleStagger.InitialDelay(Seed, name, interval);

    private static JobStatus Status(JobScheduler scheduler, string name) => scheduler.GetStatus().Single(s => s.Name == name);

    [Fact]
    public void Le_decalage_initial_est_stable_et_borne()
    {
        var delays = Enumerable.Range(0, 200)
            .Select(index => ScheduleStagger.InitialDelay(new Guid(index, 1, 2, [3, 4, 5, 6, 7, 8, 9, 10]), "samples", Minute))
            .ToArray();

        Assert.Equal(ScheduleStagger.InitialDelay(Seed, "samples", Minute), ScheduleStagger.InitialDelay(Seed, "samples", Minute));
        Assert.All(delays, delay => Assert.InRange(delay, TimeSpan.Zero, Minute - TimeSpan.FromTicks(1)));
        Assert.True(delays.Distinct().Count() > 190, "Les postes doivent être répartis sur l'intervalle.");
        Assert.True(delays.Min() < TimeSpan.FromSeconds(10) && delays.Max() > TimeSpan.FromSeconds(50), "Répartition trop étroite.");
        Assert.InRange(ScheduleStagger.InitialDelay(Seed, "inventory", TimeSpan.FromHours(1)), TimeSpan.Zero, ScheduleStagger.MaxInitialDelay);
    }

    [Fact]
    public async Task Une_execution_immediate_peut_etre_demandee_sans_doubler_une_execution_en_cours()
    {
        var job = TestJob.Every("heartbeat", 30);
        var scheduler = Create(null, job);

        Assert.True(scheduler.RequestRun("heartbeat"));
        Assert.False(scheduler.RequestRun("inconnu"));
        Assert.Equal(TimeSpan.FromSeconds(30), scheduler.Tick(_stop));
        await scheduler.WhenIdleAsync();

        Assert.Equal(1, job.Executions);
        Assert.Equal(TimeSpan.FromSeconds(30), Status(scheduler, "heartbeat").NextRunIn);
    }

    [Fact]
    public void Rien_ne_s_execute_avant_la_premiere_echeance()
    {
        var job = TestJob.Every("samples", 60);
        var scheduler = Create(null, job);
        var due = FirstDue("samples", Minute);
        _time.Advance(due - TimeSpan.FromMilliseconds(1));

        var wait = scheduler.Tick(_stop);

        Assert.Equal(0, job.Executions);
        Assert.Equal(TimeSpan.FromMilliseconds(1), wait);
    }

    [Fact]
    public async Task Les_executions_suivent_la_grille_sans_derive_meme_si_le_reveil_est_tardif()
    {
        var job = TestJob.Every("samples", 60);
        var scheduler = Create(null, job);
        _time.Advance(FirstDue("samples", Minute) + TimeSpan.FromSeconds(5));

        for (var cycle = 1; cycle <= 10; cycle++)
        {
            scheduler.Tick(_stop);
            await scheduler.WhenIdleAsync();

            Assert.Equal(cycle, job.Executions);
            Assert.Equal(TimeSpan.FromSeconds(55), Status(scheduler, "samples").NextRunIn);
            _time.Advance(Minute);
        }

        var status = Status(scheduler, "samples");
        Assert.Equal(10, status.RunCount);
        Assert.Equal(0, status.MissedSlots);
        Assert.Equal(JobOutcome.Succeeded, status.LastOutcome);
    }

    [Fact]
    public async Task Une_echeance_est_ignoree_tant_que_l_execution_precedente_n_est_pas_terminee()
    {
        var gate = new TaskCompletionSource<JobRunReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = TestJob.Every("samples", 60);
        job.Behavior = _ => gate.Task;
        var scheduler = Create(null, job);
        _time.Advance(FirstDue("samples", Minute));

        scheduler.Tick(_stop);
        await Eventually.TrueAsync(() => job.Executions == 1, "première exécution démarrée");
        _time.Advance(Minute);
        scheduler.Tick(_stop);

        var blocked = Status(scheduler, "samples");
        Assert.Equal(1, job.Executions);
        Assert.Equal(1, blocked.SkippedCount);
        Assert.True(blocked.IsRunning);

        gate.SetResult(JobRunReport.Ok("terminé"));
        await scheduler.WhenIdleAsync();
        _time.Advance(Minute);
        scheduler.Tick(_stop);
        await scheduler.WhenIdleAsync();

        Assert.Equal(2, job.Executions);
    }

    [Fact]
    public async Task Un_travail_bloque_n_empeche_pas_les_autres_et_est_signale_en_depassement()
    {
        var stuck = TestJob.Every("stuck", 60, timeout: TimeSpan.FromSeconds(10));
        stuck.Behavior = _ => new TaskCompletionSource<JobRunReport>().Task;
        var healthy = TestJob.Every("healthy", 60);
        var scheduler = Create(null, stuck, healthy);
        _time.Advance(ScheduleStagger.MaxInitialDelay);

        for (var cycle = 0; cycle < 3; cycle++)
        {
            scheduler.Tick(_stop);
            var expected = cycle + 1;
            await Eventually.TrueAsync(() => healthy.Executions == expected, "le travail sain continue");
            _time.Advance(Minute);
        }

        Assert.Equal(1, stuck.Executions);
        var status = Status(scheduler, "stuck");
        Assert.True(status.IsRunning);
        Assert.True(status.IsOverdue);
        Assert.Equal(2, status.SkippedCount);
    }

    [Fact]
    public async Task Le_delai_maximal_annule_l_execution()
    {
        var job = TestJob.Every("samples", 60, timeout: TimeSpan.FromSeconds(10));
        job.Behavior = async cancellationToken =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return JobRunReport.Ok("impossible");
        };
        var scheduler = Create(null, job);
        _time.Advance(FirstDue("samples", Minute));

        scheduler.Tick(_stop);
        await Eventually.TrueAsync(() => job.Executions == 1, "exécution démarrée");
        _time.Advance(TimeSpan.FromSeconds(11));
        await scheduler.WhenIdleAsync();

        var status = Status(scheduler, "samples");
        Assert.Equal(JobOutcome.TimedOut, status.LastOutcome);
        Assert.False(status.IsRunning);
    }

    [Fact]
    public async Task Un_echec_est_enregistre_sans_arreter_la_cadence()
    {
        var job = TestJob.Every("samples", 60);
        job.Behavior = _ => throw new InvalidOperationException("panne");
        var scheduler = Create(null, job);
        _time.Advance(FirstDue("samples", Minute));

        scheduler.Tick(_stop);
        await scheduler.WhenIdleAsync();
        var failed = Status(scheduler, "samples");

        job.Behavior = _ => Task.FromResult(new JobRunReport("ok", ["cpu : budget dépassé"]));
        _time.Advance(Minute);
        scheduler.Tick(_stop);
        await scheduler.WhenIdleAsync();
        var recovered = Status(scheduler, "samples");

        Assert.Equal(JobOutcome.Failed, failed.LastOutcome);
        Assert.Equal("Échec : InvalidOperationException.", failed.LastDetail);
        Assert.Equal(JobOutcome.Succeeded, recovered.LastOutcome);
        Assert.Equal(["cpu : budget dépassé"], recovered.LastWarnings);
    }

    [Fact]
    public async Task Apres_une_veille_une_seule_execution_puis_retour_sur_la_grille()
    {
        var job = TestJob.Every("samples", 60);
        var scheduler = Create(null, job);
        _time.Advance(FirstDue("samples", Minute));
        scheduler.Tick(_stop);
        await scheduler.WhenIdleAsync();

        _time.Advance(TimeSpan.FromSeconds(3601));
        scheduler.Tick(_stop);
        scheduler.Tick(_stop);
        await scheduler.WhenIdleAsync();

        var status = Status(scheduler, "samples");
        Assert.Equal(2, job.Executions);
        // Échéance d+60 exécutée en retard ; d+120 à d+3600 (59 échéances) abandonnées sans rattrapage.
        Assert.Equal(59, status.MissedSlots);
        Assert.Equal(TimeSpan.FromSeconds(59), status.NextRunIn);
    }

    [Fact]
    public async Task Un_changement_de_politique_modifie_la_cadence_et_un_refus_la_conserve()
    {
        var policy = new CollectionPolicyHolder();
        var job = new TestJob("samples", CollectionIntervals.Measurements);
        var scheduler = Create(policy, job);
        _time.Advance(FirstDue("samples", Minute));
        scheduler.Tick(_stop);
        await scheduler.WhenIdleAsync();

        Assert.True(policy.Apply(1, 30, 300, 24).Applied);
        scheduler.Tick(_stop);
        Assert.Equal(TimeSpan.FromSeconds(300), Status(scheduler, "samples").Interval);
        Assert.Equal(TimeSpan.FromSeconds(300), Status(scheduler, "samples").NextRunIn);

        var refused = policy.Apply(2, 30, 10, 24);
        scheduler.Tick(_stop);
        Assert.Equal(PolicyRejectionCodes.IntervalOutOfBounds, refused.RejectionCode);
        Assert.Equal(1, policy.Current.Revision);
        Assert.Equal(TimeSpan.FromSeconds(300), Status(scheduler, "samples").Interval);

        _time.Advance(TimeSpan.FromSeconds(100));
        Assert.True(policy.Apply(3, 30, 30, 24).Applied);
        scheduler.Tick(_stop);
        await scheduler.WhenIdleAsync();

        Assert.Equal(2, job.Executions);
        Assert.Equal(TimeSpan.FromSeconds(30), Status(scheduler, "samples").NextRunIn);
    }

    [Fact]
    public void Les_cadences_derivees_respectent_les_minimums()
    {
        var fast = CollectionPolicy.LocalDefault;
        var slow = fast.Evaluate(1, 30, 600, 1).Effective;

        Assert.Equal(TimeSpan.FromMinutes(5), CollectionIntervals.Volumes(fast));
        Assert.Equal(TimeSpan.FromMinutes(10), CollectionIntervals.Volumes(slow));
        Assert.Equal(TimeSpan.FromHours(1), CollectionIntervals.InventoryScan(fast));
        Assert.Equal(TimeSpan.FromHours(1), CollectionIntervals.InventoryScan(slow));
        Assert.Equal(TimeSpan.FromSeconds(60), CollectionIntervals.Measurements(fast));
    }

    [Fact]
    public async Task La_boucle_execute_les_travaux_se_reveille_sur_changement_de_politique_et_s_arrete_proprement()
    {
        var policy = new CollectionPolicyHolder();
        var job = new TestJob("samples", CollectionIntervals.Measurements);
        var scheduler = Create(policy, job);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(_stop);

        var loop = scheduler.RunAsync(stopping.Token);
        await AdvanceUntilAsync(() => job.Executions >= 1);
        await AdvanceUntilAsync(() => job.Executions >= 2);

        policy.Apply(1, 30, 120, 24);
        await Eventually.TrueAsync(() => Status(scheduler, "samples").Interval == TimeSpan.FromSeconds(120), "politique prise en compte sans attente");

        await stopping.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(loop.IsCompletedSuccessfully);
    }

    [Fact]
    public void Deux_travaux_de_meme_nom_sont_refuses()
    {
        Assert.Throws<ArgumentException>(() => Create(null, TestJob.Every("a", 60), TestJob.Every("a", 30)));
    }

    private async Task AdvanceUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "La boucle n'a pas exécuté le travail.");
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(2, TestContext.Current.CancellationToken);
        }
    }
}
