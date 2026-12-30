using DtsMonitor.Agent.Application.Inventory;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Inventory;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Agent.Infrastructure.Storage;

namespace DtsMonitor.Agent.Infrastructure.Tests;

[Trait("Category", "Windows")]
public sealed class SqliteStateStoresTests
{
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Le_dernier_inventaire_envoye_est_conserve_et_remplace()
    {
        await using var store = await StorageFixture.CreateAsync();
        var states = new SqliteInventoryStateStore(store.Database, store.InstallationId);

        var empty = await states.ReadAsync(_cancellation);
        await states.WriteAsync(new InventoryQueueState("AAA", StorageFixture.Start), _cancellation);
        await states.WriteAsync(new InventoryQueueState("BBB", StorageFixture.Start.AddHours(1)), _cancellation);

        Assert.Null(empty);
        Assert.Equal(new InventoryQueueState("BBB", StorageFixture.Start.AddHours(1)), await states.ReadAsync(_cancellation));
    }

    [Fact]
    public async Task Apres_redemarrage_un_inventaire_inchange_n_est_pas_renvoye()
    {
        await using var store = await StorageFixture.CreateAsync();

        var first = await NewInventoryJob(store).ExecuteAsync(_cancellation);
        store.Time.Advance(TimeSpan.FromHours(1));
        var afterRestart = await NewInventoryJob(store).ExecuteAsync(_cancellation);

        Assert.EndsWith("(premier relevé).", first.Summary, StringComparison.Ordinal);
        Assert.EndsWith("aucun changement.", afterRestart.Summary, StringComparison.Ordinal);
        Assert.Equal(1, (await store.Outbox().GetUsageAsync(_cancellation)).BatchCount);
    }

    [Fact]
    public async Task Seule_la_derniere_politique_appliquee_est_active_et_rechargee()
    {
        await using var store = await StorageFixture.CreateAsync();
        var policies = new SqlitePolicyStore(store.Database, store.InstallationId, store.Time);
        var holder = new CollectionPolicyHolder();

        var none = await policies.LoadActiveAsync(_cancellation);
        holder.Apply(3, 30, 120, 12);
        await policies.SaveAppliedAsync(holder.Current, _cancellation);
        holder.Apply(4, 60, 300, 24);
        await policies.SaveAppliedAsync(holder.Current, _cancellation);

        var reloaded = await policies.LoadActiveAsync(_cancellation);
        Assert.Null(none);
        Assert.Equal(holder.Current, reloaded);
        Assert.Equal(1L, await store.ScalarAsync("SELECT count(*) FROM politique WHERE active = 1;"));
        Assert.Equal(2L, await store.ScalarAsync("SELECT count(*) FROM politique;"));
    }

    [Fact]
    public async Task Une_politique_enregistree_alteree_est_signalee()
    {
        await using var store = await StorageFixture.CreateAsync();
        var policies = new SqlitePolicyStore(store.Database, store.InstallationId, store.Time);
        await policies.SaveAppliedAsync(CollectionPolicy.LocalDefault.Evaluate(2, 30, 60, 24).Effective, _cancellation);
        await store.ExecuteAsync("UPDATE politique SET parametres = json_set(parametres, '$.sampleSeconds', 1);");

        var error = await Assert.ThrowsAsync<AgentStoreException>(() => policies.LoadActiveAsync(_cancellation));

        Assert.Equal(AgentStoreFailure.Unreadable, error.Failure);
    }

    private static InventoryJob NewInventoryJob(StorageFixture store)
    {
        var collector = new InventoryCollector([new FixedSection()], new FixedHost(), store.Time, TimeSpan.FromSeconds(30));
        return new InventoryJob(
            collector,
            new SqliteInventoryStateStore(store.Database, store.InstallationId),
            store.Outbox(),
            new CollectionPolicyHolder(),
            store.Time,
            TimeSpan.FromMinutes(2));
    }

    private sealed class FixedSection : IInventorySection
    {
        public string Name => "software";

        public IReadOnlyList<InventoryItem> Read(CancellationToken cancellationToken) =>
            [InventoryItem.Create(InventoryItemKind.Software, "Navigateur")!];
    }

    private sealed class FixedHost : IHostNameSource
    {
        public string? Read() => "POSTE-01";
    }
}
