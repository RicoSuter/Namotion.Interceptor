using System.Runtime.CompilerServices;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.History.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Registry;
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
    // Last canonical subject path seen per subject and property. Comparing the path the resolver
    // returns against the stored one detects a move without this class subscribing to anything; it
    // inherits whatever freshness the resolver's own cache has (that cache is invalidated from
    // lifecycle changes, so a reordering that attaches and detaches nothing can leave it stale). The
    // per-property inner map lets each history property of a renamed subject detect the move
    // independently, so the first property to change does not consume the rename for its siblings.
    //
    // Weak keys: a detached subject's entry disappears when it becomes unreachable. Lifecycle detach is
    // dispatched through the detaching subject's own context, which never reaches a sibling store, so
    // this cannot rely on being told when a subject goes away.
    private readonly ConditionalWeakTable<IInterceptorSubject, Dictionary<string, string>> _lastSubjectPath = new();
    private readonly Lock _pathCacheLock = new();

    // Paths whose values could not be serialized, so the warning is logged once per path. Guarded by _pathCacheLock.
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

            var subject = change.Property.Subject;
            var subjectPath = resolver.GetPath(subject, PathStyle.Canonical);
            if (subjectPath is null)
            {
                // Subject is no longer reachable (detached between change and flush); skip.
                continue;
            }

            var propertyName = change.Property.Name;
            var fullPath = HistoryPaths.Join(subjectPath, propertyName);

            lock (_pathCacheLock)
            {
                var pathsByProperty = _lastSubjectPath.GetValue(
                    subject, _ => new Dictionary<string, string>(StringComparer.Ordinal));

                if (pathsByProperty.TryGetValue(propertyName, out var previousSubjectPath) &&
                    !string.Equals(previousSubjectPath, subjectPath, StringComparison.Ordinal))
                {
                    engine.RecordMove(
                        change.ChangedTimestamp,
                        HistoryPaths.Join(previousSubjectPath, propertyName),
                        fullPath);
                }

                pathsByProperty[propertyName] = subjectPath;
            }

            // A value whose type is not a known scalar reaches the engine already encoded as JSON, so the engines
            // never see the type. A null keeps typeof(JsonElement) so the engine routes it into the same JSON column
            // as the property's other values. A value that cannot be serialized is recorded as null rather than
            // skipped, so history stops carrying the previous value forward as current.
            var value = change.GetNewValue<object>();
            var valueType = registered.Type;
            if (HistoryEligibility.IsRecordedAsJson(valueType))
            {
                valueType = typeof(JsonElement);
                if (value is not null)
                {
                    if (TrySerialize(fullPath, value, out var element))
                    {
                        value = element;
                    }
                    else
                    {
                        value = null;
                    }
                }
            }

            if (engine.TryRecord(fullPath, change.ChangedTimestamp, value, valueType))
            {
                _recordedThroughput.Add(1);
            }
        }

        return ValueTask.CompletedTask;
    }

    private bool TrySerialize(string path, object value, out JsonElement element)
    {
        try
        {
            element = HistoryJson.Serialize(value);
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            bool isFirstFailure;
            lock (_pathCacheLock)
            {
                isFirstFailure = _unserializablePaths.Add(path);
            }

            if (isFirstFailure)
            {
                logger.LogWarning(exception,
                    "History records null for a value of '{Path}' ({Type}) because it cannot be serialized to JSON; further failures of this path are not logged.",
                    path, value.GetType());
            }

            element = default;
            return false;
        }
    }

    /// <summary>
    /// Drops a detached subject's cached paths. The weak table would release them anyway once the
    /// subject became unreachable; this just does not wait for that.
    /// </summary>
    public void Forget(IInterceptorSubject subject)
    {
        lock (_pathCacheLock)
        {
            _lastSubjectPath.Remove(subject);
        }
    }
}
