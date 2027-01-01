using System.Runtime.CompilerServices;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.History.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Change;

namespace HomeBlaze.History;

/// <summary>
/// The graph-side glue between a change queue and a history engine: eligibility filtering, canonical
/// path resolution, move detection and throughput counting.
///
/// Shared by every store subject rather than reimplemented per store. The two copies this replaced
/// were identical in intent but had to stay in lockstep by hand, and move detection is the subtle
/// part: it decides which samples a later query can still reach.
/// </summary>
public sealed class HistoryChangeRecorder(IHistoryRecorder engine, ISubjectPathResolver resolver, ILogger logger)
{
    // Last canonical subject path seen per subject and property, with the history path joined from it so an
    // unmoved property does not build a new path string per change. Comparing the path the resolver
    // returns against the stored one detects a move without this class subscribing to anything; it
    // inherits whatever freshness the resolver's own cache has (that cache is invalidated from
    // lifecycle changes, so a reordering that attaches and detaches nothing can leave it stale). The
    // per-property inner map lets each history property of a renamed subject detect the move
    // independently, so the first property to change does not consume the rename for its siblings.
    //
    // Weak keys: a detached subject's entry disappears when it becomes unreachable. Lifecycle detach is
    // dispatched through the detaching subject's own context, which never reaches a sibling store, so
    // this cannot rely on being told when a subject goes away.
    private readonly ConditionalWeakTable<IInterceptorSubject, RecordedSubject> _subjects = new();

    // Changes and starting values are recorded on different threads. Held from resolving a path to recording under it, so that neither
    // records a move from a path that the other one has already replaced. Forget must not take it: it runs inside the lock of the graph.
    private readonly Lock _recordLock = new();

    // Paths whose values could not be serialized, so the warning is logged once per path. Guarded by _recordLock.
    private readonly HashSet<string> _unserializablePaths = new(StringComparer.Ordinal);

    private readonly ThroughputCounter _incomingThroughput = new();
    private readonly ThroughputCounter _recordedThroughput = new();

    /// <summary>Average incoming changes per second (eligible [State] changes observed).</summary>
    public double IncomingChangesPerSecond => _incomingThroughput.CurrentRate;

    /// <summary>Average recorded changes per second (samples the engine accepted).</summary>
    public double RecordedChangesPerSecond => _recordedThroughput.CurrentRate;

    /// <summary>
    /// The change-queue filter: only properties with history (<see cref="HistoryEligibility.HasHistory"/>) are worth queueing.
    /// </summary>
    public static bool IsEligible(PropertyReference propertyReference) =>
        propertyReference.TryGetRegisteredProperty() is { } registered && registered.HasHistory();

    /// <summary>
    /// Resolves and records one flushed batch of changes.
    /// </summary>
    public ValueTask RecordBatch(ReadOnlyMemory<SubjectPropertyChange> changes)
    {
        var span = changes.Span;
        for (var index = 0; index < span.Length; index++)
        {
            var change = span[index];

            var registered = change.Property.TryGetRegisteredProperty();
            if (registered is null || !registered.HasHistory())
            {
                continue;
            }

            _incomingThroughput.Add(1);
            Record(registered, change.ChangedTimestamp, change.GetNewValue<object>());
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Returns whether values of the subject can be recorded, which needs a path.
    /// </summary>
    internal bool HasPath(IInterceptorSubject subject) => resolver.GetPath(subject, PathStyle.Canonical) is not null;

    /// <summary>
    /// Resolves the path of a property with history and records one value of it.
    /// </summary>
    internal void Record(RegisteredSubjectProperty property, DateTimeOffset timestamp, object? value)
    {
        using var scope = _recordLock.EnterScope();

        var subject = property.Subject;
        var subjectPath = resolver.GetPath(subject, PathStyle.Canonical);
        if (subjectPath is null)
        {
            // Subject is no longer reachable (detached between change and flush); skip.
            return;
        }

        var propertyName = property.Name;
        var recorded = _subjects.GetOrCreateValue(subject);
        var seen = recorded.Properties.TryGetValue(propertyName, out var state);
        if (!seen || !string.Equals(state.SubjectPath, subjectPath, StringComparison.Ordinal))
        {
            var newPath = HistoryPaths.Join(subjectPath, propertyName);
            if (seen)
            {
                engine.RecordMove(timestamp, state.FullPath, newPath);
            }

            state = (subjectPath, newPath, state.SampleAfterStart);
            recorded.Properties[propertyName] = state;
        }

        // A null keeps typeof(JsonElement) so the engine routes it into the same JSON column as the property's
        // other values. An unserializable value is recorded as null rather than skipped, so history stops carrying
        // the previous value forward as current.
        var valueType = property.Type;
        if (HistoryEligibility.IsRecordedAsJson(valueType))
        {
            valueType = typeof(JsonElement);
            if (value is not null)
            {
                value = SerializeOrNull(state.FullPath, value, property.Type);
            }
        }

        if (engine.TryRecord(state.FullPath, timestamp, value, valueType))
        {
            _recordedThroughput.Add(1);
        }

        if (state.SampleAfterStart > recorded.Start)
        {
            return;
        }

        if (timestamp > recorded.Start)
        {
            recorded.Properties[propertyName] = state with { SampleAfterStart = timestamp };
        }
        else if (timestamp < recorded.Start && string.Equals(subjectPath, recorded.StartPath, StringComparison.Ordinal))
        {
            // A source can report a value that it measured before the start. The value is known from the start on, and replaces the
            // starting value, which would otherwise count as the newer one. Not after a later sample, which is newer than this value,
            // and not after a move, because at the start the path can have belonged to another subject.
            engine.TryRecordCorrection(state.FullPath, recorded.Start, value, valueType);
        }
    }

    /// <summary>
    /// Sets the time from which on the values of the subject are recorded.
    /// </summary>
    internal void SetStart(IInterceptorSubject subject, DateTimeOffset start)
    {
        lock (_recordLock)
        {
            var recorded = _subjects.GetOrCreateValue(subject);
            recorded.Start = start;
            recorded.StartPath = resolver.GetPath(subject, PathStyle.Canonical);
        }
    }

    private object? SerializeOrNull(string path, object value, Type declaredType)
    {
        try
        {
            return HistoryJson.Serialize(value, declaredType);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (_unserializablePaths.Add(path))
            {
                logger.LogWarning(exception,
                    "History records null for a value of '{Path}' ({Type}) because it cannot be serialized to JSON; further failures of this path are not logged.",
                    path, value.GetType());
            }

            return null;
        }
    }

    /// <summary>
    /// Drops a detached subject's cached paths. The weak table would release them anyway once the
    /// subject became unreachable; this just does not wait for that.
    /// </summary>
    public void Forget(IInterceptorSubject subject) => _subjects.Remove(subject);

    // Guarded by _recordLock.
    private sealed class RecordedSubject
    {
        // SampleAfterStart is the time of a sample later than Start, or an earlier time when there is none.
        public Dictionary<string, (string SubjectPath, string FullPath, DateTimeOffset SampleAfterStart)> Properties { get; } = new(StringComparer.Ordinal);

        public DateTimeOffset Start { get; set; } = DateTimeOffset.MinValue;

        public string? StartPath { get; set; }
    }
}
