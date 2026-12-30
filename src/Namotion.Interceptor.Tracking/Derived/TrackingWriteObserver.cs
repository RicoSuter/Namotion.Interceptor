using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Tracking.Derived;

/// <summary>
/// Runs once per write after the whole interceptor chain: first reconciles a write that may have missed the attach of
/// its subject, then requests the recalculation of every derived property that depends on the written property. A
/// request raised while the thread holds a lifecycle lock is queued (<see cref="PostLockQueue"/>), and the anchor write
/// of queued work drains it here.
/// </summary>
internal sealed class TrackingWriteObserver : IPropertyWriteObserver
{
    internal static readonly TrackingWriteObserver Instance = new();

    // The data of the derived property whose recalculation this thread publishes, so its publication finds the data
    // without a lookup.
    [ThreadStatic]
    private static DerivedPropertyData? _publication;

    internal static void EnsureRegistered() => PropertyAccessObservation.SetWriteObserver(Instance);

    /// <summary>
    /// Marks <paramref name="data"/> as published on this thread until <see cref="ExitPublication"/>, which takes the
    /// returned value.
    /// </summary>
    internal static DerivedPropertyData? EnterPublication(DerivedPropertyData data)
    {
        var previous = _publication;
        _publication = data;
        return previous;
    }

    internal static void ExitPublication(DerivedPropertyData? previous) => _publication = previous;

    public void OnPropertyWritten(in PropertyWriteObservation write)
    {
        if (write.IsWritten)
        {
            // W2 ("The Version Protocol" in docs/design/tracking-derived-properties.md): the value landed before the
            // gate and the data are read, so an evaluation that creates the data later reads this value. Also the
            // writer's fence of SubjectLifecycleAttachments.ReconcileMissedWrite.
            Interlocked.MemoryBarrier();
            if (write.MayHaveMissedInterceptors)
            {
                CompleteMissedWrite(write);
                return;
            }
        }

        CompleteWrite(write);
    }

    // Before the recalculations, like the reconciliation in the chain, so a getter reads the reconciled graph.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CompleteMissedWrite(in PropertyWriteObservation write)
    {
        // Entered again, so a write of a lifecycle handler is nested in this one. At the depth of this write it would
        // pass for the anchor write and drain the queued work under the lifecycle lock.
        var depth = PropertyAccessObservation.EnterWrite();
        try
        {
            SubjectLifecycleAttachments.ReconcileMissedWrite(write.Property);
        }
        catch (Exception exception) when (write.HasFailed)
        {
            DerivedPropertyOwnership.TraceDropped("Reconciling a failed write threw", exception);
        }
        finally
        {
            PropertyAccessObservation.ExitWrite(depth);
            CompleteWrite(write);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CompleteWrite(in PropertyWriteObservation write)
    {
        if (PostLockQueue.IsAnchorWrite(write.Depth))
        {
            CompleteAnchorWrite(write);
            return;
        }

        var data = TryGetWrittenData(write);
        if (data is not null)
        {
            RequestRecalculations(write, data, segment: null);
        }
    }

    // The anchor write was announced in its chain; its own requests join the work queued under the lock, which runs
    // now: the queued deliveries first, then the recalculations.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CompleteAnchorWrite(in PropertyWriteObservation write)
    {
        var segment = PostLockQueue.Pop();
        try
        {
            var data = TryGetWrittenData(write);
            if (data is not null)
            {
                RequestRecalculations(write, data, segment);
            }
        }
        catch
        {
            // The popped segment drains in any case, so its deliveries do not stay pending and hold back later ones;
            // the exception in flight wins.
            PostLockQueue.CompleteAnchorWrite(segment, write.RawTimestamp, hasWriteFailed: true);
            throw;
        }

        PostLockQueue.CompleteAnchorWrite(segment, write.RawTimestamp, write.HasFailed);
    }

    /// <summary>
    /// W2 to W5 ("The Version Protocol" in docs/design/tracking-derived-properties.md) for a change of the graph state of
    /// <paramref name="subject"/> (<see cref="DerivedGraphDependencies"/>). Called after the graph state changed.
    /// </summary>
    internal static void OnGraphChanged(IInterceptorSubject subject, bool hasFailed = false)
    {
        // No graph dependency has data while the graph gate is not raised, see "Graph gate" in
        // docs/design/tracking-derived-properties.md.
        if (!DerivedGraphDependencies.IsGateRaised)
        {
            return;
        }

        // W2: the graph state changed before its data is looked up.
        Interlocked.MemoryBarrier();
        RequestGraphRecalculations(DerivedGraphDependencies.Of(subject), hasFailed);
    }

    /// <summary>
    /// W2 to W5 ("The Version Protocol" in docs/design/tracking-derived-properties.md) for a change of the graph state of
    /// <paramref name="subject"/> and of the children of <paramref name="holder"/>
    /// (<see cref="DerivedGraphDependencies"/>). Called after a subject was attached or detached through a property
    /// of <paramref name="holder"/>, once both changed.
    /// </summary>
    internal static void OnGraphChanged(IInterceptorSubject subject, IInterceptorSubject holder)
    {
        if (!DerivedGraphDependencies.IsGateRaised)
        {
            return;
        }

        // W2, once for every graph dependency: all of them changed before the first data lookup.
        Interlocked.MemoryBarrier();
        RequestGraphRecalculations(DerivedGraphDependencies.Of(subject), hasFailed: false);
        RequestGraphRecalculations(DerivedGraphDependencies.ChildrenOf(holder), hasFailed: false);
    }

    /// <summary>
    /// W2 to W5 ("The Version Protocol" in docs/design/tracking-derived-properties.md) for a change of the graph state of
    /// every subject in <paramref name="children"/> and of the children of <paramref name="holder"/>
    /// (<see cref="DerivedGraphDependencies"/>). Called after the children moved within a property of
    /// <paramref name="holder"/>.
    /// </summary>
    internal static void OnChildrenMoved(ReadOnlySpan<SubjectChild> children, IInterceptorSubject holder)
    {
        if (!DerivedGraphDependencies.IsGateRaised)
        {
            return;
        }

        // W2, once for every graph dependency: all of them changed before the first data lookup.
        Interlocked.MemoryBarrier();
        foreach (var child in children)
        {
            RequestGraphRecalculations(DerivedGraphDependencies.Of(child.Subject), hasFailed: false);
        }

        RequestGraphRecalculations(DerivedGraphDependencies.ChildrenOf(holder), hasFailed: false);
    }

    private static void RequestGraphRecalculations(PropertyReference graph, bool hasFailed)
    {
        var data = graph.TryGetDerivedPropertyData();
        if (data is not null)
        {
            RequestRecalculations(
                new PropertyWriteObservation(graph, isWritten: true, rawTimestamp: 0, isDerivedRecalculation: false, depth: 0, hasFailed: hasFailed, mayHaveMissedInterceptors: false),
                data, segment: null);
        }
    }

    private static DerivedPropertyData? TryGetWrittenData(in PropertyWriteObservation write)
    {
        if (!write.IsWritten)
        {
            return null;
        }

        // W3, after the fence of OnPropertyWritten (W2). The gate is raised before the first data of the subject's type
        // is stored: not raised means no data.
        var property = write.Property;
        if (!DerivedPropertyTypeGate.Of(property.Subject).IsRaised)
        {
            return null;
        }

        return write.IsDerivedRecalculation && _publication is { } publication && publication.Property == property
            ? publication
            : property.TryGetDerivedPropertyData();
    }

    private static void RequestRecalculations(in PropertyWriteObservation write, DerivedPropertyData data, PostLockQueue.Segment? segment)
    {
        var property = write.Property;

        // W4, then W5 ("The Version Protocol" in docs/design/tracking-derived-properties.md): the used-by set is read
        // after the version moved.
        var newVersion = Interlocked.Increment(ref data.Version);
        if (DerivedPropertyRecorder.IsEvaluatingOnThisThread)
        {
            // A getter that writes what it read (or a write it triggers on this thread) does not fail the version check.
            DerivedPropertyRecorder.Current.OnOwnWrite(property, newVersion);
        }

        var isSettableDerived = !write.IsDerivedRecalculation &&
                                Volatile.Read(ref data.IsDerived) &&
                                property.Metadata.SetValue is not null;
        var dependents = data.GetUsedByProperties();
        if (!isSettableDerived && dependents.IsEmpty)
        {
            return;
        }

        // A write under a lifecycle lock queues its requests. Under an anchor write they take that write's timestamp at
        // the drain; at a release anchor, which has no write, they keep this write's.
        segment ??= PostLockQueue.TryGetOpenSegment();
        if (segment is not null)
        {
            Enqueue(segment, property, segment.AnchorDepth == 0 ? write.RawTimestamp : 0, isSettableDerived, dependents);
            return;
        }

        RequestNow(write, isSettableDerived, dependents);
    }

    private static void RequestNow(in PropertyWriteObservation write, bool isSettableDerived, ReadOnlySpan<PropertyReference> dependents)
    {
        // Every dependent is requested, also after one threw (an observer of its change). A request that throws ends
        // this loop and RequestAfterException requests the remaining dependents, so the loop runs without a handler
        // per request. No segment is open, so the thread holds no lifecycle lock and each request runs directly.
        var property = write.Property;
        var rawTimestamp = write.RawTimestamp;
        var next = 0;
        try
        {
            if (isSettableDerived)
            {
                DerivedPropertyOwnership.Request(property, ResolveTimestamp(ref rawTimestamp), DerivedPropertyOwnership.AnyAttachCount);
            }

            while (next < dependents.Length)
            {
                var dependent = dependents[next++];
                if (dependent != property)
                {
                    DerivedPropertyOwnership.Request(dependent, ResolveTimestamp(ref rawTimestamp), DerivedPropertyOwnership.AnyAttachCount);
                }
            }
        }
        catch (Exception exception)
        {
            RequestAfterException(write, dependents[next..], rawTimestamp, exception);
        }
    }

    private static void Enqueue(
        PostLockQueue.Segment segment, PropertyReference property, long rawTimestamp, bool isSettableDerived,
        ReadOnlySpan<PropertyReference> dependents)
    {
        if (isSettableDerived)
        {
            PostLockQueue.AddRequest(segment, property, rawTimestamp);
        }

        foreach (var dependent in dependents)
        {
            if (dependent != property)
            {
                PostLockQueue.AddRequest(segment, dependent, rawTimestamp);
            }
        }
    }

    // The first exception is rethrown after the remaining dependents were requested, unless the write itself failed:
    // its own exception is in flight and wins, and the dependent's exception is traced.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RequestAfterException(
        in PropertyWriteObservation write, ReadOnlySpan<PropertyReference> remaining, long rawTimestamp, Exception exception)
    {
        var property = write.Property;
        var firstException = ExceptionDispatchInfo.Capture(exception);
        foreach (var dependent in remaining)
        {
            if (dependent != property)
            {
                try
                {
                    DerivedPropertyOwnership.Request(dependent, ResolveTimestamp(ref rawTimestamp), DerivedPropertyOwnership.AnyAttachCount);
                }
                catch (Exception)
                {
                    // Only the first exception is rethrown or traced.
                }
            }
        }

        DerivedPropertyOwnership.ThrowOrTrace(firstException, rethrow: !write.HasFailed, "a dependent of a failed write threw");
    }

    // A write without a context has no timestamp: resolved at its first request, so every dependent shares it. A
    // time source that throws leaves 0, which the next request resolves again.
    internal static long ResolveTimestamp(ref long rawTimestamp)
    {
        if (rawTimestamp == 0)
        {
            rawTimestamp = SubjectChangeContext.Current.ResolveChangedTimestamp();
        }

        return rawTimestamp;
    }
}
