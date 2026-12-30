using DtsMonitor.Agent.Application.Inventory;
using DtsMonitor.Agent.Application.Outbox;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Inventory;
using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Application.Tests;

/// <summary>Travail de test au comportement programmable.</summary>
internal sealed class TestJob(string name, Func<CollectionPolicy, TimeSpan> interval, TimeSpan? timeout = null) : IScheduledJob
{
    private int _executions;

    public Func<CancellationToken, Task<JobRunReport>> Behavior { get; set; } = _ => Task.FromResult(JobRunReport.Ok("ok"));

    public int Executions => Volatile.Read(ref _executions);

    public string Name => name;

    public TimeSpan Timeout => timeout ?? TimeSpan.FromSeconds(20);

    public static TestJob Every(string name, int seconds, TimeSpan? timeout = null) =>
        new(name, _ => TimeSpan.FromSeconds(seconds), timeout);

    public TimeSpan IntervalFor(CollectionPolicy policy) => interval(policy);

    public Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _executions);
        return Behavior(cancellationToken);
    }
}

/// <summary>Boîte d'envoi en mémoire : attribue des séquences consécutives, comme le fera la file SQLite.</summary>
internal sealed class MemoryOutbox : IBatchOutbox
{
    private readonly Lock _gate = new();
    private readonly List<LocalBatch> _batches = [];
    private long _sequence;

    public Exception? FailWith { get; set; }

    public IReadOnlyList<LocalBatch> Batches
    {
        get
        {
            lock (_gate)
            {
                return _batches.ToArray();
            }
        }
    }

    public Task<IReadOnlyList<LocalBatch>> EnqueueAsync(IReadOnlyList<BatchDraft> drafts, CancellationToken cancellationToken)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        lock (_gate)
        {
            var written = drafts
                .Select(draft => draft.ToBatch(BatchId.New(), ++_sequence, Contexts.Moment))
                .ToArray();
            _batches.AddRange(written);
            return Task.FromResult<IReadOnlyList<LocalBatch>>(written);
        }
    }
}

/// <summary>État d'inventaire en mémoire.</summary>
internal sealed class MemoryInventoryState : IInventoryStateStore
{
    public InventoryQueueState? State { get; set; }

    public int Writes { get; private set; }

    public Task<InventoryQueueState?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(State);

    public Task WriteAsync(InventoryQueueState state, CancellationToken cancellationToken)
    {
        State = state;
        Writes++;
        return Task.CompletedTask;
    }
}

internal static class Eventually
{
    /// <summary>Attend (en temps réel) qu'une condition devienne vraie : les travaux s'exécutent sur le pool de threads.</summary>
    public static async Task TrueAsync(Func<bool> condition, string because)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Condition non atteinte : {because}");
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
