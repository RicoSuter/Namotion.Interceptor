using System.Threading.Channels;
using HomeBlaze.Abstractions.Messaging;

namespace HomeBlaze.Services.Diagnostics;

/// <summary>
/// Keeps the most recent events that subjects published in memory, for the recent event log. Registered by
/// <see cref="ServiceCollectionExtensions.AddHomeBlazeServices"/>.
/// </summary>
public sealed class RecentEventStore
{
    internal const int DefaultCapacity = 1000;
    internal const int MaximumCapacity = 10_000;
    internal const int QueueCapacity = 4096;

    private readonly Lock _lock = new();

    /// <summary>
    /// Serializes reading a configuration and applying it with <see cref="Configure"/> across all subjects that
    /// configure this store, so the store never ends up with values read before a concurrent change.
    /// </summary>
    internal Lock ConfigurationLock { get; } = new();

    // Guarded by _lock: a ring of _count entries starting at the oldest, _start.
    private RecentEventEntry[] _entries = new RecentEventEntry[DefaultCapacity];
    private int _start;
    private int _count;

    // Read without the lock by the observer on the publishing thread, which must never wait; mirrors _entries.Length.
    private volatile int _capacity = DefaultCapacity;

    private RecentEventCapture? _activeCapture;
    private long _totalCount;
    private long _droppedCount;
    private long _changeVersion;

    internal RecentEventStore()
    {
    }

    /// <summary>The most entries that are kept; 0 keeps none.</summary>
    internal int Capacity => _capacity;

    /// <summary>The entries currently kept.</summary>
    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    /// <summary>Entries added since the process started, including ones that were dropped since.</summary>
    internal long TotalCount => Interlocked.Read(ref _totalCount);

    /// <summary>Events that were discarded because the capture queue was full.</summary>
    internal long DroppedCount => Interlocked.Read(ref _droppedCount);

    /// <summary>Increases whenever entries were added.</summary>
    internal long ChangeVersion => Interlocked.Read(ref _changeVersion);

    /// <summary>Sets the capacity, clamped to 0..<see cref="MaximumCapacity"/>. A smaller capacity drops the oldest entries.</summary>
    internal void Configure(int capacity)
    {
        capacity = Math.Clamp(capacity, 0, MaximumCapacity);

        lock (_lock)
        {
            if (capacity != _entries.Length)
            {
                Resize(capacity);
            }

            _capacity = capacity;
        }
    }

    internal void Add(RecentEventEntry entry)
    {
        bool added;
        lock (_lock)
        {
            added = AddCore(entry);
        }

        if (added)
        {
            Interlocked.Increment(ref _totalCount);
            Interlocked.Increment(ref _changeVersion);
        }
    }

    /// <summary>Adds the entries in order under one lock, so a batch is visible all at once.</summary>
    internal void AddRange(IReadOnlyList<RecentEventEntry> entries)
    {
        var added = 0;
        lock (_lock)
        {
            for (var index = 0; index < entries.Count; index++)
            {
                if (AddCore(entries[index]))
                {
                    added++;
                }
            }
        }

        if (added > 0)
        {
            Interlocked.Add(ref _totalCount, added);
            Interlocked.Increment(ref _changeVersion);
        }
    }

    /// <summary>
    /// Returns up to <paramref name="maxCount"/> entries, newest first, that match all given filters: a subject
    /// path starting with <paramref name="subjectPath"/> (an entry without a path never matches), an event type
    /// equal to <paramref name="eventType"/>, and a timestamp at or after <paramref name="since"/>. Text filters ignore case.
    /// </summary>
    internal List<RecentEventEntry> GetEntries(string? subjectPath, string? eventType, DateTimeOffset? since, int maxCount)
    {
        // Copied under the lock and filtered outside it, so a query never holds up a publishing thread for long.
        RecentEventEntry[] snapshot;
        lock (_lock)
        {
            snapshot = new RecentEventEntry[_count];
            for (var index = 0; index < _count; index++)
            {
                snapshot[index] = _entries[(_start + index) % _entries.Length];
            }
        }

        var result = new List<RecentEventEntry>(Math.Min(maxCount, snapshot.Length));
        for (var index = snapshot.Length - 1; index >= 0 && result.Count < maxCount; index--)
        {
            var entry = snapshot[index];
            if ((since is null || entry.Timestamp >= since) &&
                (string.IsNullOrEmpty(eventType) || string.Equals(entry.EventType, eventType, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(subjectPath) ||
                 entry.SubjectPath?.StartsWith(subjectPath, StringComparison.OrdinalIgnoreCase) == true))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    /// <summary>
    /// Starts queueing the events of <paramref name="eventBus"/> for the caller to read, or returns null while another
    /// capture is active. Only one capture may be active, from its start until it is disposed, so a single consumer
    /// converts and adds the entries in order.
    /// </summary>
    internal RecentEventCapture? TryStartCapture(IEventBus eventBus)
    {
        var capture = new RecentEventCapture(this, eventBus);
        if (Interlocked.CompareExchange(ref _activeCapture, capture, null) is not null)
        {
            return null;
        }

        try
        {
            capture.Start();
        }
        catch
        {
            ReleaseCapture(capture);
            throw;
        }

        return capture;
    }

    internal void ReleaseCapture(RecentEventCapture capture) =>
        Interlocked.CompareExchange(ref _activeCapture, null, capture);

    internal void CountDropped() => Interlocked.Increment(ref _droppedCount);

    // Called under _lock; false when the capacity is 0.
    private bool AddCore(RecentEventEntry entry)
    {
        var capacity = _entries.Length;
        if (capacity == 0)
        {
            return false;
        }

        var index = (_start + _count) % capacity;
        if (_count == capacity)
        {
            _start = (_start + 1) % capacity;
        }
        else
        {
            _count++;
        }

        _entries[index] = entry;
        return true;
    }

    // Keeps the newest entries that fit; called under _lock.
    private void Resize(int capacity)
    {
        var kept = Math.Min(_count, capacity);
        var entries = new RecentEventEntry[capacity];
        for (var index = 0; index < kept; index++)
        {
            entries[index] = _entries[(_start + _count - kept + index) % _entries.Length];
        }

        _entries = entries;
        _start = 0;
        _count = kept;
    }
}
