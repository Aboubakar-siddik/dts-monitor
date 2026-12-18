using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Application.Tests;

internal static class Contexts
{
    public static readonly DateTimeOffset Moment = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    /// <summary>Contexte avec une horloge monotone exprimée en millisecondes.</summary>
    public static CollectionContext At(double seconds) =>
        new(Moment.AddSeconds(seconds), (long)(seconds * 1000), 1000);
}

internal sealed class ScriptedTimesSource(params object[] steps) : ISystemTimesSource
{
    private int _index;

    public CpuTimesSample Read() => steps[_index++] switch
    {
        CpuTimesSample sample => sample,
        Exception exception => throw exception,
        _ => throw new InvalidOperationException(),
    };
}

internal sealed class StubMemorySource(Func<MemoryStatus> read) : IMemoryStatusSource
{
    public MemoryStatus Read() => read();
}

internal sealed class StubVolumeSource(params VolumeReading[] volumes) : IVolumeSource
{
    public IReadOnlyList<VolumeReading> ReadFixedVolumes() => volumes;
}

internal sealed class ScriptedNetworkSource(params NetworkCounters[][] steps) : INetworkCounterSource
{
    private int _index;

    public IReadOnlyList<NetworkCounters> ReadActiveInterfaces() => steps[_index++];
}

internal sealed class DelegateCollector(string name, Func<CollectionContext, IReadOnlyList<Observation>> collect) : IMeasurementCollector
{
    public int Calls { get; private set; }

    public string Name => name;

    public IReadOnlyList<Observation> Collect(CollectionContext context)
    {
        Calls++;
        return collect(context);
    }
}

/// <summary>Horloge de test pilotée manuellement (horodatage monotone en millisecondes).</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = Contexts.Moment;
    private long _timestamp;

    public override long TimestampFrequency => 1000;

    public override DateTimeOffset GetUtcNow() => _now;

    public override long GetTimestamp() => _timestamp;

    public void Advance(TimeSpan delta)
    {
        _now += delta;
        _timestamp += (long)delta.TotalMilliseconds;
    }
}
