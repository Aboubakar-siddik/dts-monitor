using System.Text.Json;
using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Application.Outbox;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Infrastructure.Collection;
using PcSentinel.Agent.Infrastructure.Transport;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Infrastructure.Tests;

/// <summary>Travail de mesure avec les vraies sources Windows du poste de test.</summary>
[Trait("Category", "Windows")]
public sealed class MeasurementJobIntegrationTests
{
    [Fact]
    public async Task Deux_executions_reelles_produisent_des_lots_conformes_au_contrat()
    {
        var outbox = new CollectingOutbox();
        var runner = new MeasurementCollectionRunner(
            [
                new CpuUsageCollector(new WindowsSystemTimesSource()),
                new MemoryCollector(new WindowsMemoryStatusSource()),
                new NetworkThroughputCollector(new WindowsNetworkCounterSource()),
            ],
            TimeProvider.System,
            TimeSpan.FromSeconds(2));
        var job = new MeasurementJob("samples", runner, outbox, CollectionIntervals.Measurements, TimeSpan.FromSeconds(20));

        var first = await job.ExecuteAsync(TestContext.Current.CancellationToken);
        await Task.Delay(1_000, TestContext.Current.CancellationToken);
        var second = await job.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Empty(first.Warnings);
        Assert.Empty(second.Warnings);
        Assert.Equal([1L, 2L], outbox.Batches.Select(b => b.Sequence));
        var request = AgentContractMapper.ToRequest(outbox.Batches);
        var json = JsonSerializer.Serialize(request, AgentJsonContext.Default.BatchRequestDto);
        Assert.Contains("\"metric\":\"cpu.usage\"", json, StringComparison.Ordinal);
        Assert.Contains("\"metric\":\"memory.used\"", json, StringComparison.Ordinal);
    }

    private sealed class CollectingOutbox : IBatchOutbox
    {
        private long _sequence;

        public List<LocalBatch> Batches { get; } = [];

        public Task<IReadOnlyList<LocalBatch>> EnqueueAsync(IReadOnlyList<BatchDraft> drafts, CancellationToken cancellationToken)
        {
            var written = drafts.Select(d => d.ToBatch(BatchId.New(), ++_sequence, DateTimeOffset.UtcNow)).ToArray();
            Batches.AddRange(written);
            return Task.FromResult<IReadOnlyList<LocalBatch>>(written);
        }
    }
}
