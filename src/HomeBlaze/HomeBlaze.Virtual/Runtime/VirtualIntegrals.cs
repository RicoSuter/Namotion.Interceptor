using HomeBlaze.History;
using HomeBlaze.Services;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Derived;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// The integrals of a virtual subject and its nested subjects. While started, each adds up its source on every change of
/// it and on a timer, so that a value that stays the same is added up too, and continues from its last recorded sum.
/// Publishing is left to the timer, so that a source that changes often does not record the sum as often.
/// </summary>
internal sealed class VirtualIntegrals(SubjectPathResolver resolver, TimeProvider timeProvider, ILogger logger)
{
    private static readonly TimeSpan FirstInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    // A source that changes faster than it is read is added up again by the next change or tick.
    private const int MaximumReadsPerChange = 10;

    private readonly Lock _lock = new();
    private readonly List<Entry> _entries = [];
    private ITimer? _timer;
    private int _isTicking;

    /// <summary>Called on every tick with what the integrals wait for to continue from their recorded sum, or with null.</summary>
    public Action<string?>? WaitingChanged { get; set; }

    /// <summary>
    /// Adds the integral behind <paramref name="property"/> that adds up <paramref name="source"/>;
    /// <paramref name="path"/> names it in messages. Called once per property, before <see cref="Start"/>.
    /// </summary>
    public void Add(PropertyReference property, PropertyReference source, VirtualIntegral integral, string path)
    {
        lock (_lock)
        {
            if (_timer is not null)
            {
                throw new InvalidOperationException("An integral cannot be added while the integrals are started.");
            }

            _entries.Add(new Entry(property, source, integral, path));
        }
    }

    /// <summary>Begins anew, so that every integral has no value until it is restored. Does nothing while started.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_timer is not null || _entries.Count == 0)
            {
                return;
            }

            foreach (var entry in _entries)
            {
                entry.Start();
            }

            _timer = timeProvider.CreateTimer(state => _ = TickAsync(), null, FirstInterval, Interval);
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
            foreach (var entry in _entries)
            {
                entry.Stop();
            }
        }
    }

    private async Task TickAsync()
    {
        Entry[] entries;
        lock (_lock)
        {
            entries = _timer is null ? [] : [.. _entries];
        }

        // On every tick, as a pause that is too long is not counted, also while a history store takes its time.
        foreach (var entry in entries)
        {
            entry.AddUp();
        }

        // A slow history store must not let the lookups pile up.
        if (Interlocked.Exchange(ref _isTicking, 1) == 1)
        {
            return;
        }

        try
        {
            var waiting = new List<string>();
            foreach (var entry in entries)
            {
                if (!entry.Integral.IsRestored && await TryRestoreAsync(entry).ConfigureAwait(false) is { } waitingFor)
                {
                    waiting.Add($"{entry.Path}: waits for {waitingFor}");
                }

                Publish(entry);
            }

            WaitingChanged?.Invoke(waiting.Count == 0 ? null : string.Join("; ", waiting));
        }
        catch (Exception exception)
        {
            // Nothing awaits a tick, and the next one tries again.
            logger.LogError(exception, "The integrals of a virtual subject could not be updated.");
        }
        finally
        {
            Volatile.Write(ref _isTicking, 0);
        }
    }

    private void Publish(Entry entry)
    {
        try
        {
            entry.Publish();
        }
        catch (Exception exception)
        {
            // Thrown by an observer of the sum, which must not keep the other integrals from publishing.
            logger.LogError(exception, "An observer of the integral {Path} failed.", entry.Path);
        }
    }

    // Returns what the integral waits for, or null when it is restored.
    private async ValueTask<string?> TryRestoreAsync(Entry entry)
    {
        var registry = entry.Property.Subject.Context.TryGetService<ISubjectRegistry>();
        if (registry is null || entry.Property.TryGetRegisteredProperty()?.GetHistoryPath(resolver) is not { } historyPath)
        {
            return "its path in the graph";
        }

        try
        {
            var result = await HistoryRestore.TryGetLastNumberAsync(registry, historyPath, CancellationToken.None).ConfigureAwait(false);
            if (result.IsReady)
            {
                if (result.Value is null)
                {
                    // Right for a new integral, but a lost sum cannot be told from it, and later restarts continue from here.
                    logger.LogWarning(
                        "The integral {Path} starts at 0, as history has no value for it. A property or subject that was renamed has a new path and starts anew.",
                        historyPath);
                }

                entry.Integral.Restore(result.Value);
            }

            return result.WaitingFor;
        }
        catch (Exception exception)
        {
            // Repeats while it fails; the status message shows it.
            logger.LogDebug(exception, "The last sum of {Path} could not be read from history.", historyPath);
            return $"a history store that fails: {exception.Message}";
        }
    }

    private sealed class Entry(PropertyReference property, PropertyReference source, VirtualIntegral integral, string path) : IPropertyChangeObserver
    {
        private IDisposable? _subscription;

        public PropertyReference Property => property;

        public VirtualIntegral Integral => integral;

        public string Path => path;

        // Start and Stop are called under the lock of the integrals.
        public void Start()
        {
            integral.Start();
            property.RecalculateDerivedProperty();

            // Subscribed before the first read, so that no change is missed in between.
            _subscription = source.SubscribeInline(this);
            AddUp();
        }

        public void Stop()
        {
            _subscription?.Dispose();
            _subscription = null;
        }

        public void Publish()
        {
            if (integral.Publish())
            {
                property.RecalculateDerivedProperty();
            }
        }

        // On the thread that wrote the source.
        void IPropertyChangeObserver.OnChange(in SubjectPropertyChange change) => AddUp();

        // The source is read instead of the change, as changes can arrive out of order. It is read again after it was
        // added, as another thread can have added a newer value in between, which the older one would replace.
        public void AddUp()
        {
            for (var read = 0; read < MaximumReadsPerChange; read++)
            {
                var value = ReadSource();
                integral.Advance(value);
                if (ReadSource() == value)
                {
                    return;
                }
            }
        }

        private decimal? ReadSource() => (decimal?)source.Metadata.GetValue?.Invoke(source.Subject);
    }
}
