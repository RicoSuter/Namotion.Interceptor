using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.InMemory;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// A house whose values are recorded in an in-memory history store that covers the time from the start until <see cref="Now"/>.
/// </summary>
internal sealed class RecordedHouse
{
    public static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

    private readonly InMemoryHistoryStore _store;

    public RecordedHouse(DateTimeOffset start, DateTimeOffset now)
    {
        Now = start;
        _store = new InMemoryHistoryStore(100, 10_000_000, TimeSpan.FromDays(10_000), 1_000, () => Now);
        Now = now;
    }

    public DateTimeOffset Now { get; set; }

    public IHistoryStore Store => _store;

    public RecordedHouse Record(string path, DateTimeOffset timestamp, decimal? value)
    {
        _store.Record(path, timestamp, value, typeof(decimal?));
        return this;
    }

    public RecordedHouse Record(string path, DateTimeOffset timestamp, object? value, Type type)
    {
        _store.Record(path, timestamp, value, type);
        return this;
    }

    public RecordedHouse RecordPluggedIn(string path, DateTimeOffset timestamp, bool? value)
    {
        _store.Record(path, timestamp, value, typeof(bool?));
        return this;
    }

    /// <summary>Records the value of an enum, which is stored by its name.</summary>
    public RecordedHouse RecordName<T>(string path, DateTimeOffset timestamp, T? value)
        where T : struct, Enum =>
        Record(path, timestamp, value, typeof(T?));

    /// <summary>Reads with a new reader, which knows nothing from other reads.</summary>
    public Task<HouseTimeline> ReadAsync(RecordedSources sources, DateTimeOffset from, DateTimeOffset to) =>
        new TimelineReader(() => [_store]).ReadAsync(sources, from, to, Step, CancellationToken.None);
}
