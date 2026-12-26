using System.Runtime.InteropServices;
using HomeBlaze.Host.Services.Navigation.Building;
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
/// build read, and publishes it only when it shows something else. Nothing runs while nothing changes. A build walks
/// the whole graph only after its structure changed. The tree is built for no viewer and holds every page, so this class
/// gives it to nobody outside the assembly; a component gets what its viewer may see from <see cref="ViewerNavigation"/>.
/// </summary>
/// <remarks>
/// Follows the intercepted properties a build reads, and the structure of the graph through
/// <see cref="SubjectPathResolver.PathsVersion"/>. Not followed: whether a type is browsable or has a page component,
/// and titles or icons computed from state that is not intercepted. When a build runs, and when one that throws is
/// retried, is described on <see cref="NavigationTreeOptions"/>; a build that throws keeps the previous tree.
/// </remarks>
public sealed partial class NavigationTreeService : IDisposable
{
    private static readonly long MaximumBackOffTicks = TimeSpan.FromSeconds(30).Ticks;
    private static readonly long MaximumAdaptiveGapTicks = TimeSpan.FromSeconds(30).Ticks;
    private static readonly long DebounceLimitTicks = TimeSpan.FromMinutes(1).Ticks;
    private static readonly long MinimumGapLimitTicks = TimeSpan.FromMinutes(1).Ticks;
    private static readonly long MaximumDelayLimitTicks = TimeSpan.FromMinutes(10).Ticks;

    // The gap after a build is at least this many times the shorter of the last two builds, so that builds of up to
    // 1.5 s take at most about 5% of a core; that part is at most MaximumAdaptiveGapTicks, so that slow builds cannot
    // stall the tree for long.
    private const int GapPerBuildDuration = 20;

    private readonly SubjectPathResolver _pathResolver;
    private readonly long _debounceTicks;
    private readonly long _minimumGapTicks;
    private readonly long _maximumDelayTicks;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly long _startTimestamp;
    private readonly NavigationTreeBuilder _builder;
    private readonly ChangeFollower _follower;
    private readonly ITimer _timer;
    private readonly NavigationTreeHolder _holder = new(InterceptorSubjectContext.Create()
        .WithPropertyChangeSubscriptions()
        .WithReadPropertyRecorder());

    // Taken before any lock of the graph and never in a change callback. Guards the builder and the fields below.
    private readonly Lock _buildLock = new();
    private readonly Dictionary<PropertyReference, Subscription> _subscriptions = [];
    private IInterceptorSubject? _root;
    private NavigationTree _tree = NavigationTree.Empty;
    private long _builtGeneration;
    private bool _isBuildRequired;
    private long _lastBuildEndTicks;
    // The durations of the last two builds after the first, which runs cold; -1 before there is one.
    private long _lastBuildDurationTicks = -1;
    private long _previousBuildDurationTicks = -1;
    private long _backOffTicks;

    // Written by change callbacks without a lock. The times are ticks since the service was created.
    private long _generation;
    private int _isScheduled;
    private long _firstChangeTicks;
    private long _lastChangeTicks;

    // Written under the build lock and read by renders without it. Set before the readers are told of a failed build and
    // cleared before they are told of one that succeeded, so that the render that follows sees it.
    private volatile bool _isFailing;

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
        options ??= new NavigationTreeOptions();
        _debounceTicks = GetTicks(options.Debounce, 1, DebounceLimitTicks, "options.Debounce");
        _minimumGapTicks = GetTicks(options.MinimumGap, 0, MinimumGapLimitTicks, "options.MinimumGap");
        _maximumDelayTicks = GetTicks(options.MaximumDelay, 0, MaximumDelayLimitTicks, "options.MaximumDelay");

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

    /// <summary>Gets the number of walks over the graph.</summary>
    internal int StructureBuildCount => _builder.StructureBuildCount;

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
    /// Gets the unfiltered tree of <paramref name="root"/>, which only <see cref="ViewerNavigation"/> reads, to filter it
    /// for its viewer. The service follows the root for its lifetime from the first call on. A
    /// render that reads it renders again when a new tree is published. The first call builds the tree on the calling
    /// thread. Returns <see cref="NavigationTree.Empty"/> until a build of the root is published; after the service is
    /// disposed, the last tree. Does not throw for the root it follows.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="root"/> is not the root of the first call.</exception>
    internal NavigationTree GetTree(IInterceptorSubject root)
    {
        ArgumentNullException.ThrowIfNull(root);

        // Read through the holder, so that a render that calls this records the tree.
        var tree = _holder.Tree;
        if (ReferenceEquals(tree.Root, root))
        {
            return tree;
        }

        lock (_buildLock)
        {
            if (_root is null)
            {
                if (_isDisposed)
                {
                    return NavigationTree.Empty;
                }

                _root = root;
                _isBuildRequired = true;
                Build(isFirstBuild: true);
            }
            else if (!ReferenceEquals(_root, root))
            {
                throw new InvalidOperationException(
                    "The navigation tree service follows one root for its lifetime, the root of the first request.");
            }

            return _tree;
        }
    }

    /// <summary>
    /// Makes a render that calls this, and <see cref="GetTree"/>, render again after every build, also after one that
    /// publishes no tree and after one that throws, which leaves the last tree to filter. A build follows every change of
    /// the structure of the graph, on which what a viewer may read depends as well. While builds fail, the render follows
    /// the structure itself, because the next build can be the longest back-off away.
    /// </summary>
    /// <remarks>
    /// Call it after <see cref="GetTree"/> and before filtering. When called after the filter, a render that does not
    /// follow the structure yet misses a change during the filter, and can keep showing an entry the viewer may no longer
    /// read. When called before <see cref="GetTree"/>, a build that succeeds in between can leave the render following the
    /// structure until it renders again.
    /// </remarks>
    internal void TrackBuilds()
    {
        // Before the flag, so that a build that changes the flag after it is read makes the render run again.
        _ = _holder.UnpublishedBuildNumber;
        if (_isFailing)
        {
            _ = _pathResolver.PathsVersion;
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
                Arm(dueTicks - now);
                return;
            }

            Build(isFirstBuild: false);
        }
    }

    // Under the build lock. The first change after the gap, or the back-off of a failed build, is due right away. A
    // change within it is due after the debounce after the last change, at most the maximum delay after the first, and
    // not before the gap ends.
    private long GetDueTicks()
    {
        var gapEndTicks = _lastBuildEndTicks + Math.Max(GetGapTicks(), _backOffTicks);
        var firstChangeTicks = Volatile.Read(ref _firstChangeTicks);
        if (firstChangeTicks >= gapEndTicks)
        {
            return firstChangeTicks;
        }

        var debounceDueTicks = Math.Min(
            Volatile.Read(ref _lastChangeTicks) + _debounceTicks,
            firstChangeTicks + _maximumDelayTicks);

        return Math.Max(debounceDueTicks, gapEndTicks);
    }

    // Under the build lock.
    private long GetGapTicks()
    {
        var durationTicks = _previousBuildDurationTicks < 0
            ? Math.Max(_lastBuildDurationTicks, 0)
            : Math.Min(_lastBuildDurationTicks, _previousBuildDurationTicks);

        return Math.Max(_minimumGapTicks, Math.Min(MaximumAdaptiveGapTicks, durationTicks * GapPerBuildDuration));
    }

    // Under the build lock. Builds the tree of _root, unless it is not required and nothing changed since the last
    // build. A build that throws keeps the previous tree and is retried with back-off.
    //
    // A seqlock reader of the registry's structure version (docs/registry.md): a build that started on an odd version,
    // or after which the version differs, may have seen part of a structure change. It is published like any other, and
    // schedules the next build with the normal timing, which shows the change. The builder keeps the structure of a walk
    // under the versions read before it, so a torn walk is never reused, because the structure version only grows.
    private void Build(bool isFirstBuild)
    {
        // A full fence before the generation is read: a change whose increment this read misses arms the timer again.
        Interlocked.Exchange(ref _isScheduled, 0);
        var generation = Volatile.Read(ref _generation);
        if (!_isBuildRequired && generation == _builtGeneration)
        {
            return;
        }

        var startTicks = GetNowTicks();
        Exception? failure = null;
        var isTorn = false;
        var isPublished = false;
        var isWalked = false;
        Interlocked.Increment(ref _buildCount);
        try
        {
            var registry = _root!.Context.TryGetService<ISubjectRegistry>();
            var structureVersion = registry?.StructureVersion ?? 0;
            var structureBuildCount = _builder.StructureBuildCount;

            NavigationTree tree;
            using (ReadPropertyRecorder.RecordOnCurrentThread(_follower))
            {
                // First, so that a structure change from here on schedules the next build.
                var pathsVersion = _pathResolver.PathsVersion;
                tree = _builder.Build(_root, _tree, pathsVersion, structureVersion);
            }

            isWalked = _builder.StructureBuildCount != structureBuildCount;

            // The registry reads of the build complete before the version is read again.
            Interlocked.MemoryBarrier();
            isTorn = (structureVersion & 1) != 0 || structureVersion != (registry?.StructureVersion ?? 0);

            _builtGeneration = generation;
            _isBuildRequired = false;
            ReleaseUnread();

            if (isTorn)
            {
                MarkChanged();
            }

            _isFailing = false;
            if (!ReferenceEquals(tree, _tree))
            {
                // Outside the recording of the build, so that the service does not follow its own holder. Written
                // first, so that the retry after a write that throws publishes again.
                _holder.Tree = tree;
                _tree = tree;
                Interlocked.Increment(ref _publishCount);
                isPublished = true;
            }
            else
            {
                _holder.UnpublishedBuildNumber = _buildCount;
            }

            _backOffTicks = 0;
        }
        catch (Exception exception)
        {
            failure = exception;
            _isBuildRequired = true;
            _isFailing = true;
            NotifyOfFailedBuild();
        }

        _lastBuildEndTicks = GetNowTicks();
        var durationTicks = _lastBuildEndTicks - startTicks;
        if (!isFirstBuild)
        {
            _previousBuildDurationTicks = _lastBuildDurationTicks;
            _lastBuildDurationTicks = durationTicks;
        }

        if (failure is null)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                LogBuild(_logger, TimeSpan.FromTicks(durationTicks), isWalked, isTorn, isPublished, _subscriptions.Count);
            }
        }
        else
        {
            // The subscriptions stay, so that a change still schedules a build, which waits for the back-off.
            _backOffTicks = _backOffTicks == 0
                ? Math.Max(GetGapTicks(), _debounceTicks)
                : Math.Min(_backOffTicks * 2, MaximumBackOffTicks);

            _logger.LogError(failure, "Failed to build the navigation tree, retrying in {BackOff}.",
                TimeSpan.FromTicks(Math.Max(GetGapTicks(), _backOffTicks)));

            Schedule(_lastBuildEndTicks);
        }
    }

    // Under the build lock. The change that started the build can have made a page unreadable, so readers filter the last
    // tree again although it stays.
    private void NotifyOfFailedBuild()
    {
        try
        {
            _holder.UnpublishedBuildNumber = _buildCount;
        }
        catch (Exception exception)
        {
            // Publishing may be what threw. The build is retried, which notifies the readers again.
            _logger.LogWarning(exception, "The readers of the navigation tree could not be told of a failed build.");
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

        subscription.BuildNumber = _buildCount;
    }

    // Under the build lock. Releases what the last build did not read.
    private void ReleaseUnread()
    {
        // Removing the current entry while enumerating is supported by Dictionary.
        foreach (var (property, subscription) in _subscriptions)
        {
            if (subscription.BuildNumber != _buildCount)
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

    // Arms the timer once per batch of changes, until a build takes the batch. The timer decides when the batch is
    // due, so that nothing is computed or built on the writing thread.
    private void Schedule(long now)
    {
        if (Interlocked.CompareExchange(ref _isScheduled, 1, 0) == 0)
        {
            Volatile.Write(ref _firstChangeTicks, now);
            Arm(TimeSpan.TicksPerMillisecond);
        }
    }

    private void Arm(long delayTicks)
    {
        // Rounded up to whole milliseconds, at least one: a system timer truncates a shorter delay to zero, which fires
        // at once and finds the build not due yet, again and again.
        var delay = TimeSpan.FromMilliseconds(
            Math.Max(1, (delayTicks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond));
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

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Built the navigation tree in {Duration} (walked: {IsWalked}, torn: {IsTorn}, published: {IsPublished}, followed properties: {SubscriptionCount}).")]
    private static partial void LogBuild(
        ILogger logger, TimeSpan duration, bool isWalked, bool isTorn, bool isPublished, int subscriptionCount);

    private static long GetTicks(TimeSpan value, long minimumTicks, long maximumTicks, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value.Ticks, minimumTicks, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Ticks, maximumTicks, name);
        return value.Ticks;
    }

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
