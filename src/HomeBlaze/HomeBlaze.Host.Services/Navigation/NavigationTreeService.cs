using System.Runtime.InteropServices;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Recorder;

namespace HomeBlaze.Host.Services.Navigation;

/// <summary>
/// Keeps one navigation tree of the root for all readers: builds it again shortly after a change of something the last
/// build read, and publishes it only when it shows something else. Nothing runs while nothing changes.
/// </summary>
/// <remarks>
/// Follows the intercepted properties a build reads, and the structure of the graph through
/// <see cref="SubjectPathResolver.PathsVersion"/>. Not followed: whether a type is browsable or has a page component,
/// and titles or icons computed from state that is not intercepted. A build that throws keeps the previous tree and is
/// retried after the longer of <see cref="NavigationTreeOptions.MinimumGap"/> and
/// <see cref="NavigationTreeOptions.Debounce"/>, which doubles with each further consecutive failure up to 30 seconds.
/// </remarks>
public sealed class NavigationTreeService : IDisposable
{
    private static readonly TimeSpan MaximumBackOff = TimeSpan.FromSeconds(30);

    private readonly SubjectPathResolver _pathResolver;
    private readonly NavigationTreeOptions _options;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly long _startTimestamp;
    private readonly NavigationTreeBuilder _builder;
    private readonly ChangeFollower _follower;
    private readonly ITimer _timer;
    private readonly NavigationTreeHolder _holder = new(InterceptorSubjectContext.Create()
        .WithEqualityCheck()
        .WithPropertyChangeSubscriptions()
        .WithReadPropertyRecorder());

    // Taken before any lock of the graph and never in a change callback. Guards the builder and the fields below.
    private readonly Lock _buildLock = new();
    private readonly Dictionary<PropertyReference, Subscription> _subscriptions = [];
    private IInterceptorSubject? _root;
    private NavigationTree _tree = NavigationTree.Empty;
    private int _buildNumber;
    private long _builtGeneration;
    private bool _isBuildRequired;
    private long _lastBuildEndTicks;
    private TimeSpan _backOff;

    // Written by change callbacks without a lock. The times are ticks since the service was created.
    private long _generation;
    private int _isScheduled;
    private long _firstChangeTicks;
    private long _lastChangeTicks;

    private volatile bool _isDisposed;
    private int _buildCount;
    private int _publishCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="NavigationTreeService"/> class.
    /// </summary>
    public NavigationTreeService(
        SubjectComponentRegistry componentRegistry,
        SubjectPathResolver pathResolver,
        TimeProvider timeProvider,
        NavigationTreeOptions? options = null,
        ILogger<NavigationTreeService>? logger = null)
    {
        _pathResolver = pathResolver;
        _options = options ?? new NavigationTreeOptions();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.Debounce, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MinimumGap, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaximumDelay, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaximumAttempts, 1, nameof(options));

        _logger = logger ?? (ILogger)NullLogger.Instance;
        _timeProvider = timeProvider;
        _startTimestamp = timeProvider.GetTimestamp();
        _builder = new NavigationTreeBuilder(componentRegistry, pathResolver, _logger);
        _follower = new ChangeFollower(this);

        // The timer runs builds for all readers, so it does not take the execution context of whoever created it.
        using (ExecutionContext.SuppressFlow())
        {
            _timer = timeProvider.CreateTimer(
                static state => ((NavigationTreeService)state!).OnTimer(),
                this,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Gets the number of builds.</summary>
    internal int BuildCount => Volatile.Read(ref _buildCount);

    /// <summary>Gets the number of published trees.</summary>
    internal int PublishCount => Volatile.Read(ref _publishCount);

    /// <summary>Gets the number of followed properties.</summary>
    internal int SubscriptionCount
    {
        get
        {
            lock (_buildLock)
            {
                return _subscriptions.Count;
            }
        }
    }

    /// <summary>
    /// Gets the tree of <paramref name="root"/>. A render that reads it renders again when a new tree is published.
    /// Builds the tree on the calling thread when this root is not followed yet, and from then on follows this root.
    /// Returns the last published tree, which can be of another root, while the build of this root fails or after
    /// the service is disposed.
    /// </summary>
    public NavigationTree GetTree(IInterceptorSubject root)
    {
        ArgumentNullException.ThrowIfNull(root);

        // Read through the holder, so that a render that calls this records the tree.
        var tree = _holder.Tree;
        if (ReferenceEquals(tree.Root, root) || _isDisposed)
        {
            return tree;
        }

        lock (_buildLock)
        {
            if (!_isDisposed && !ReferenceEquals(_root, root))
            {
                _root = root;
                _isBuildRequired = true;
                Build();
            }

            return _tree;
        }
    }

    /// <summary>
    /// Stops following the graph. A build that runs now completes; no build starts after this returns.
    /// </summary>
    public void Dispose()
    {
        lock (_buildLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _timer.Dispose();
            foreach (var subscription in _subscriptions.Values)
            {
                subscription.Handle?.Dispose();
            }

            _subscriptions.Clear();
            _root = null;
        }
    }

    private void OnTimer()
    {
        lock (_buildLock)
        {
            if (_isDisposed || _root is null)
            {
                return;
            }

            var now = GetNowTicks();
            var dueTicks = GetDueTicks();
            if (now < dueTicks)
            {
                Arm(TimeSpan.FromTicks(dueTicks - now));
                return;
            }

            Build();
        }
    }

    // Under the build lock. The debounce after the last change, at most the maximum delay after the first, and not
    // before the gap, or the back-off of a failed build, after the end of the last build.
    private long GetDueTicks()
    {
        var debounceDue = Math.Min(
            Volatile.Read(ref _lastChangeTicks) + _options.Debounce.Ticks,
            Volatile.Read(ref _firstChangeTicks) + _options.MaximumDelay.Ticks);

        return Math.Max(debounceDue, _lastBuildEndTicks + Math.Max(_options.MinimumGap.Ticks, _backOff.Ticks));
    }

    // Under the build lock. Builds the tree of _root, unless it is not required and nothing changed since the last
    // build. A build that throws keeps the previous tree and is retried with back-off.
    private void Build()
    {
        // A full fence before the generation is read: a change whose increment this read misses arms the timer again.
        Interlocked.Exchange(ref _isScheduled, 0);
        var generation = Volatile.Read(ref _generation);
        if (!_isBuildRequired && generation == _builtGeneration)
        {
            return;
        }

        try
        {
            var tree = BuildConsistent(_root!);
            _builtGeneration = generation;
            _isBuildRequired = false;
            ReleaseUnread();

            if (!ReferenceEquals(tree, _tree))
            {
                // Outside the recording of the build, so that the service does not follow its own holder. Written
                // first, so that the retry after a write that throws publishes again.
                _holder.Tree = tree;
                _tree = tree;
                Interlocked.Increment(ref _publishCount);
            }

            _backOff = TimeSpan.Zero;
        }
        catch (Exception exception)
        {
            // The subscriptions stay, so that a change still schedules a build, which waits for the back-off.
            _isBuildRequired = true;
            _backOff = _backOff == TimeSpan.Zero
                ? TimeSpan.FromTicks(Math.Max(_options.MinimumGap.Ticks, _options.Debounce.Ticks))
                : TimeSpan.FromTicks(Math.Min(_backOff.Ticks * 2, MaximumBackOff.Ticks));

            _logger.LogError(exception, "Failed to build the navigation tree, retrying in {BackOff}.",
                TimeSpan.FromTicks(Math.Max(_options.MinimumGap.Ticks, _backOff.Ticks)));

            Schedule(GetNowTicks());
        }

        _lastBuildEndTicks = GetNowTicks();
    }

    // A seqlock reader of the registry's structure version (docs/registry.md): a build counts only when it started on an
    // even version that is unchanged after it. The last attempt is published anyway and another build is scheduled.
    private NavigationTree BuildConsistent(IInterceptorSubject root)
    {
        var registry = root.Context.TryGetService<ISubjectRegistry>();
        for (var attempt = 1; ; attempt++)
        {
            var structureVersion = registry?.StructureVersion ?? 0;

            // Waits briefly for a structure change to end; a build that starts during one is repeated.
            var spinWait = new SpinWait();
            while ((structureVersion & 1) != 0 && !spinWait.NextSpinWillYield)
            {
                spinWait.SpinOnce();
                structureVersion = registry!.StructureVersion;
            }

            var tree = BuildOnce(root);

            // The registry reads of the build complete before the version is read again.
            Interlocked.MemoryBarrier();
            if ((structureVersion & 1) == 0 && structureVersion == (registry?.StructureVersion ?? 0))
            {
                return tree;
            }

            if (attempt >= _options.MaximumAttempts)
            {
                MarkChanged();
                return tree;
            }
        }
    }

    private NavigationTree BuildOnce(IInterceptorSubject root)
    {
        _buildNumber++;
        Interlocked.Increment(ref _buildCount);
        using (ReadPropertyRecorder.RecordOnCurrentThread(_follower))
        {
            // First, so that a structure change from here on schedules the next build.
            _ = _pathResolver.PathsVersion;
            return _builder.Build(root, _tree);
        }
    }

    // On the build thread under the build lock, before the value of the property is read.
    private void OnRead(PropertyReference property)
    {
        ref var subscription = ref CollectionsMarshal.GetValueRefOrAddDefault(_subscriptions, property, out var exists);
        if (!exists)
        {
            try
            {
                // Before the value is read, so that a change written after the read is delivered.
                subscription.Handle = property.SubscribeInline(_follower);
            }
            catch (Exception exception)
            {
                // Runs inside the read, which must not fail because its property cannot be followed. The entry stays
                // without a handle, so the property stays unfollowed and is not logged again while builds read it.
                _logger.LogWarning(exception, "Property {Property} of {Subject} cannot be followed by the navigation.",
                    property.Name, property.Subject.GetType().Name);
            }
        }

        subscription.BuildNumber = _buildNumber;
    }

    // Under the build lock. Releases what the last build did not read.
    private void ReleaseUnread()
    {
        // Removing the current entry while enumerating is supported by Dictionary.
        foreach (var (property, subscription) in _subscriptions)
        {
            if (subscription.BuildNumber != _buildNumber)
            {
                _subscriptions.Remove(property);
                subscription.Handle?.Dispose();
            }
        }
    }

    // On the writing thread, possibly under locks of the graph: no lock of the service, no allocation and no build.
    private void MarkChanged()
    {
        Interlocked.Increment(ref _generation);
        var now = GetNowTicks();
        Volatile.Write(ref _lastChangeTicks, now);
        Schedule(now);
    }

    // Arms the timer once per batch of changes, until a build takes the batch.
    private void Schedule(long now)
    {
        if (Interlocked.CompareExchange(ref _isScheduled, 1, 0) == 0)
        {
            Volatile.Write(ref _firstChangeTicks, now);
            Arm(_options.Debounce);
        }
    }

    private void Arm(TimeSpan delay)
    {
        try
        {
            _timer.Change(delay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Disposed: nothing is built anymore.
        }
    }

    private long GetNowTicks() => _timeProvider.GetElapsedTime(_startTimestamp).Ticks;

    // Receives the reads of a build and the changes of what it read, without exposing either on the service.
    private sealed class ChangeFollower(NavigationTreeService service) : IReadPropertyRecorderTarget, IPropertyChangeObserver
    {
        public void OnRead(PropertyReference property) => service.OnRead(property);

        public void OnChange(in SubjectPropertyChange change) => service.MarkChanged();
    }

    private struct Subscription
    {
        public IDisposable? Handle;
        public int BuildNumber;
    }
}
