using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Domain.Inventory;
using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Application.Tests;

public sealed class CollectionJobsTests
{
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    private static MeasurementCollectionRunner Runner(params IMeasurementCollector[] collectors) =>
        new(collectors, TimeProvider.System, TimeSpan.FromSeconds(5));

    private static DelegateCollector Producing(string name, int count) =>
        new(name, context => Enumerable.Range(0, count)
            .Select(index => Observation.Valid(Metric.CpuUsage, $"{name}{index}", context.MeasuredAt, 12.5))
            .ToArray());

    [Fact]
    public async Task Les_mesures_sont_mises_en_file_par_lots_de_500_avec_des_sequences_consecutives()
    {
        var outbox = new MemoryOutbox();
        var job = new MeasurementJob("samples", Runner(Producing("a", 700), Producing("b", 501)), outbox, CollectionIntervals.Measurements, TimeSpan.FromSeconds(20));

        var report = await job.ExecuteAsync(_cancellation);

        var batches = outbox.Batches.Cast<MeasurementBatch>().ToArray();
        Assert.Equal([1L, 2L, 3L], batches.Select(b => b.Sequence));
        Assert.Equal([500, 500, 201], batches.Select(b => b.Observations.Count));
        Assert.Equal("1201 observation(s) mise(s) en file dans 3 lot(s).", report.Summary);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public async Task Un_collecteur_en_echec_est_signale_sans_bloquer_les_autres()
    {
        var outbox = new MemoryOutbox();
        var failing = new DelegateCollector("memory", _ => throw new InvalidOperationException());
        var job = new MeasurementJob("samples", Runner(Producing("cpu", 2), failing), outbox, CollectionIntervals.Measurements, TimeSpan.FromSeconds(20));

        var report = await job.ExecuteAsync(_cancellation);

        Assert.Single(outbox.Batches);
        Assert.Equal(["memory : Échec : InvalidOperationException."], report.Warnings);
    }

    [Fact]
    public async Task Aucune_observation_ne_cree_aucun_lot()
    {
        var outbox = new MemoryOutbox();
        var job = new MeasurementJob("volumes", Runner(Producing("v", 0)), outbox, CollectionIntervals.Volumes, TimeSpan.FromSeconds(20));

        var report = await job.ExecuteAsync(_cancellation);

        Assert.Empty(outbox.Batches);
        Assert.Equal("Aucune observation produite.", report.Summary);
    }

    [Fact]
    public async Task L_inventaire_n_est_envoye_qu_au_premier_releve_en_cas_de_changement_ou_a_l_echeance()
    {
        var time = new FakeTimeProvider(Contexts.Moment);
        var labels = new List<string> { "Navigateur", "Bureautique" };
        var (job, outbox, state) = InventoryJobWith(time, () => labels);

        var first = await job.ExecuteAsync(_cancellation);
        time.Advance(TimeSpan.FromHours(1));
        var unchanged = await job.ExecuteAsync(_cancellation);
        labels.Add("Antivirus");
        time.Advance(TimeSpan.FromHours(1));
        var changed = await job.ExecuteAsync(_cancellation);
        time.Advance(TimeSpan.FromHours(24));
        var elapsed = await job.ExecuteAsync(_cancellation);

        Assert.Equal("Relevé de 2 élément(s) mis en file (premier relevé).", first.Summary);
        Assert.Equal("Relevé de 2 élément(s) non envoyé : aucun changement.", unchanged.Summary);
        Assert.Equal("Relevé de 3 élément(s) mis en file (contenu modifié).", changed.Summary);
        Assert.Equal("Relevé de 3 élément(s) mis en file (intervalle d'inventaire écoulé).", elapsed.Summary);
        Assert.Equal([1L, 2L, 3L], outbox.Batches.Select(b => b.Sequence));
        Assert.All(outbox.Batches, batch => Assert.IsType<InventoryBatch>(batch));
        Assert.Equal(time.GetUtcNow(), state.State!.QueuedAt);
    }

    [Fact]
    public async Task L_etat_n_est_pas_enregistre_si_la_mise_en_file_echoue()
    {
        var time = new FakeTimeProvider(Contexts.Moment);
        var (job, outbox, state) = InventoryJobWith(time, () => ["Navigateur"]);
        outbox.FailWith = new IOException("disque plein");

        await Assert.ThrowsAsync<IOException>(() => job.ExecuteAsync(_cancellation));

        Assert.Null(state.State);
        Assert.Equal(0, state.Writes);
    }

    [Fact]
    public async Task Un_releve_vide_n_est_pas_envoye_et_les_sections_en_echec_sont_signalees()
    {
        var time = new FakeTimeProvider(Contexts.Moment);
        var (job, outbox, _) = InventoryJobWith(time, () => throw new UnauthorizedAccessException());

        var report = await job.ExecuteAsync(_cancellation);

        Assert.Empty(outbox.Batches);
        Assert.Equal("Relevé de 0 élément(s) non envoyé : aucune section lue.", report.Summary);
        Assert.Equal(["software : Accès refusé."], report.Warnings);
    }

    [Fact]
    public void L_inventaire_est_releve_toutes_les_heures()
    {
        var time = new FakeTimeProvider(Contexts.Moment);
        var (job, _, _) = InventoryJobWith(time, () => []);

        Assert.Equal(InventoryJob.JobName, job.Name);
        Assert.Equal(TimeSpan.FromHours(1), job.IntervalFor(Domain.Policies.CollectionPolicy.LocalDefault));
    }

    private static (InventoryJob Job, MemoryOutbox Outbox, MemoryInventoryState State) InventoryJobWith(FakeTimeProvider time, Func<IEnumerable<string>> labels)
    {
        var collector = new InventoryCollector(
            [new SoftwareSection(labels)],
            new FixedHostName("POSTE-01"),
            time,
            TimeSpan.FromSeconds(30));
        var outbox = new MemoryOutbox();
        var state = new MemoryInventoryState();
        var job = new InventoryJob(collector, state, outbox, new CollectionPolicyHolder(), time, TimeSpan.FromMinutes(2));
        return (job, outbox, state);
    }

    private sealed class SoftwareSection(Func<IEnumerable<string>> labels) : IInventorySection
    {
        public string Name => "software";

        public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken) =>
            labels().Select(label => InventoryItem.Create(InventoryItemKind.Software, label)!).ToArray();
    }

    private sealed class FixedHostName(string name) : IHostNameSource
    {
        public string? Read() => name;
    }
}
