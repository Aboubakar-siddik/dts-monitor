using System.Text.Json;
using PcSentinel.Agent.Application.Outbox;
using PcSentinel.Agent.Domain.Delivery;
using PcSentinel.Agent.Infrastructure.Storage;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Infrastructure.Tests;

[Trait("Category", "Windows")]
public sealed class SqliteBatchOutboxTests
{
    private static readonly RetryPolicy Retry = new(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(15), () => 0.5);

    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    private static string Json(LocalBatchDto content) => JsonSerializer.Serialize(content, AgentJsonContext.Default.LocalBatchDto);

    [Fact]
    public async Task Les_lots_recoivent_des_sequences_consecutives_et_sont_chiffres_au_repos()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox();

        var batches = await outbox.EnqueueAsync(StorageFixture.Measurements(3), _cancellation);

        Assert.Equal([1L, 2L, 3L], batches.Select(b => b.Sequence));
        var rawContent = (byte[])(await store.ScalarAsync("SELECT contenu FROM lot WHERE sequence = 1;"))!;
        Assert.True(rawContent.AsSpan().IndexOf("cpu.usage"u8) < 0, "Le contenu ne doit pas être lisible en clair dans la base.");
        var progress = await outbox.GetProgressAsync(_cancellation);
        Assert.Equal(new DeliveryProgress(null, 0, 3, StorageFixture.Start, "pending"), progress);
    }

    [Fact]
    public async Task Apres_un_arret_brutal_les_lots_valides_sont_repris_avec_les_memes_identifiants()
    {
        await using var store = await StorageFixture.CreateAsync();
        await using var copy = await StorageFixture.CreateAsync(withInstallation: false);
        var outbox = store.Outbox();

        // Une connexion reste ouverte : SQLite ne fusionne pas le journal WAL dans la base, comme lors d'une coupure.
        await using (var holder = await store.Database.OpenAsync(_cancellation))
        {
            var written = await outbox.EnqueueAsync(StorageFixture.Measurements(2), _cancellation);
            var walFile = store.Database.FilePath + "-wal";
            Assert.True(new FileInfo(walFile).Length > 0, "Les lots validés doivent se trouver dans le journal WAL.");

            File.Delete(copy.Database.FilePath);
            File.Copy(store.Database.FilePath, copy.Database.FilePath);
            File.Copy(walFile, copy.Database.FilePath + "-wal");

            await copy.Database.InitializeAsync(_cancellation);
            var recovered = await store.Outbox(database: copy.Database).ReadDueAsync(50, _cancellation);

            Assert.Equal(written.Select(b => (b.Id.Value, b.Sequence)), recovered.Entries.Select(e => (e.Content.Id, e.Content.Sequence)));
            Assert.Equal(0, recovered.UnreadableCount);
        }
    }

    [Fact]
    public async Task Un_lot_sans_resultat_est_renvoye_plus_tard_a_l_identique()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox();
        await outbox.EnqueueAsync(StorageFixture.Measurements(1), _cancellation);

        var first = (await outbox.ReadDueAsync(50, _cancellation)).Entries.Single();
        first.Delivery.RecordOutcome(DeliveryOutcome.NoResult(), store.Time.GetUtcNow(), Retry);
        await outbox.SaveOutcomesAsync([first.Delivery], _cancellation);

        var beforeRetry = await outbox.ReadDueAsync(50, _cancellation);
        store.Time.Advance(first.Delivery.NextAttemptAt - store.Time.GetUtcNow());
        var retried = (await outbox.ReadDueAsync(50, _cancellation)).Entries.Single();

        Assert.Empty(beforeRetry.Entries);
        Assert.Equal(Json(first.Content), Json(retried.Content));
        Assert.Equal(1, retried.Delivery.Attempts);
    }

    [Fact]
    public async Task Un_lot_confirme_est_retire_et_sa_sequence_n_est_jamais_reutilisee()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox();
        await outbox.EnqueueAsync(StorageFixture.Measurements(3), _cancellation);

        var due = (await outbox.ReadDueAsync(50, _cancellation)).Entries;
        foreach (var entry in due)
        {
            entry.Delivery.RecordOutcome(entry.Content.Sequence == 2 ? DeliveryOutcome.Duplicate() : DeliveryOutcome.Accepted(), store.Time.GetUtcNow(), Retry);
        }

        await outbox.SaveOutcomesAsync(due.Select(e => e.Delivery).ToArray(), _cancellation);
        var cleared = await outbox.GetProgressAsync(_cancellation);
        var next = await outbox.EnqueueAsync(StorageFixture.Measurements(1), _cancellation);

        Assert.Equal(new DeliveryProgress(StorageFixture.Start, 3, 3, null, "clear"), cleared);
        Assert.Equal(4, next.Single().Sequence);
        Assert.Equal(1, (await outbox.GetUsageAsync(_cancellation)).BatchCount);
    }

    [Fact]
    public async Task Un_lot_refuse_est_isole_et_bloque_le_repere_continu()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox();
        await outbox.EnqueueAsync(StorageFixture.Measurements(3), _cancellation);

        var due = (await outbox.ReadDueAsync(50, _cancellation)).Entries;
        foreach (var entry in due)
        {
            entry.Delivery.RecordOutcome(entry.Content.Sequence == 2 ? DeliveryOutcome.Rejected("SCHEMA_INVALID") : DeliveryOutcome.Accepted(), store.Time.GetUtcNow(), Retry);
        }

        await outbox.SaveOutcomesAsync(due.Select(e => e.Delivery).ToArray(), _cancellation);

        var progress = await outbox.GetProgressAsync(_cancellation);
        var usage = await outbox.GetUsageAsync(_cancellation);
        Assert.Equal(1, progress!.ContinuousSequence);
        Assert.Equal("blocked", progress.State);
        Assert.Equal(1, usage.IsolatedCount);
        Assert.Empty((await outbox.ReadDueAsync(50, _cancellation)).Entries);
    }

    [Fact]
    public async Task Le_quota_refuse_les_nouveaux_lots_sans_supprimer_les_anciens()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox(new OutboxQuota(5, 10_000_000, 0.8));

        await outbox.EnqueueAsync(StorageFixture.Measurements(4), _cancellation);
        var warning = await outbox.GetUsageAsync(_cancellation);
        await outbox.EnqueueAsync(StorageFixture.Measurements(1), _cancellation);
        await Assert.ThrowsAsync<OutboxFullException>(() => outbox.EnqueueAsync(StorageFixture.Measurements(1), _cancellation));
        var full = await outbox.GetUsageAsync(_cancellation);

        Assert.Equal(OutboxLevel.Warning, warning.Level);
        Assert.Equal(OutboxLevel.Full, full.Level);
        Assert.Equal(5, full.BatchCount);
        Assert.Equal(5, (await outbox.GetProgressAsync(_cancellation))!.AssignedSequence);
    }

    [Fact]
    public async Task Le_quota_en_taille_est_aussi_applique()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox(new OutboxQuota(5_000, 4_000, 0.8));

        await Assert.ThrowsAsync<OutboxFullException>(() => outbox.EnqueueAsync(StorageFixture.Measurements(1, observationsPerBatch: 100), _cancellation));

        Assert.Equal(0, (await outbox.GetUsageAsync(_cancellation)).BatchCount);
    }

    [Fact]
    public async Task Un_contenu_altere_est_isole_et_jamais_envoye()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox();
        await outbox.EnqueueAsync(StorageFixture.Measurements(2), _cancellation);
        await store.ExecuteAsync("UPDATE lot SET contenu = randomblob(length(contenu)) WHERE sequence = 1;");

        var result = await outbox.ReadDueAsync(50, _cancellation);

        Assert.Equal(1, result.UnreadableCount);
        Assert.Equal(2, result.Entries.Single().Content.Sequence);
        Assert.Equal("unreadable", await store.ScalarAsync("SELECT etat FROM lot WHERE sequence = 1;"));
        Assert.Equal("blocked", (await outbox.GetProgressAsync(_cancellation))!.State);
    }

    [Fact]
    public async Task Sans_installation_active_aucun_lot_n_est_ecrit()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.Outbox().EnqueueAsync(StorageFixture.Measurements(1), _cancellation));
    }

    [Fact]
    public async Task Un_resultat_pour_un_lot_inconnu_est_refuse()
    {
        await using var store = await StorageFixture.CreateAsync();
        var outbox = store.Outbox();
        var stranger = new BatchDelivery(Domain.Batches.BatchId.New(), 9, StorageFixture.Start);
        stranger.RecordOutcome(DeliveryOutcome.Accepted(), StorageFixture.Start, Retry);

        await Assert.ThrowsAsync<InvalidOperationException>(() => outbox.SaveOutcomesAsync([stranger], _cancellation));
    }
}
