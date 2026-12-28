using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.History;

/// <summary>
/// Records the current value of every property with history once when recording starts, and again for a subject that is attached
/// later. Without it, a value that was set before is unknown until it changes.
/// </summary>
public sealed class HistoryStartingValueRecorder : IDisposable
{
    private readonly HistoryChangeRecorder _recorder;
    private readonly Func<DateTimeOffset> _getUtcNow;
    private readonly LifecycleInterceptor _lifecycle;
    private readonly ConcurrentQueue<(IInterceptorSubject Subject, DateTimeOffset KnownSince)> _pending = new();

    /// <summary>
    /// Queues all attached subjects and every subject that is attached from now on.
    /// </summary>
    /// <param name="context">The context of the graph, with lifecycle tracking and a registry.</param>
    /// <param name="recorder">The recorder of the store, whose coverage and change subscription have already started.</param>
    /// <param name="getUtcNow">The clock of the store.</param>
    public HistoryStartingValueRecorder(IInterceptorSubjectContext context, HistoryChangeRecorder recorder, Func<DateTimeOffset> getUtcNow)
    {
        _recorder = recorder;
        _getUtcNow = getUtcNow;
        _lifecycle = context.GetService<LifecycleInterceptor>();

        // Subscribed first: a subject that is attached in between is queued twice instead of never.
        _lifecycle.SubjectAttached += OnSubjectAttached;

        var now = getUtcNow();
        foreach (var subject in context.GetService<ISubjectRegistry>().KnownSubjects.Keys)
        {
            _pending.Enqueue((subject, now));
        }
    }

    /// <summary>
    /// Records the values of the queued subjects. A subject without a path stays queued until it has one or is detached.
    /// </summary>
    public void RecordPending()
    {
        for (var remaining = _pending.Count; remaining > 0 && _pending.TryDequeue(out var pending); remaining--)
        {
            // Takes the lock of the graph, so a subject whose attach is still in progress is complete afterwards.
            if (!_lifecycle.TryRunWhileAttached(pending.Subject, static () => { }) ||
                pending.Subject.TryGetRegisteredSubject() is not { } subject)
            {
                continue;
            }

            if (!_recorder.HasPath(pending.Subject))
            {
                // A subject can be created with the context of the graph and get its place in the tree later, which is no attach.
                _pending.Enqueue(pending);
                continue;
            }

            foreach (var property in subject.Properties)
            {
                RecordProperty(property, pending.KnownSince);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _lifecycle.SubjectAttached -= OnSubjectAttached;

    // Runs inside the lock of the graph, so it only queues.
    private void OnSubjectAttached(SubjectLifecycleChange change) => _pending.Enqueue((change.Subject, _getUtcNow()));

    private void RecordProperty(RegisteredSubjectProperty property, DateTimeOffset knownSince)
    {
        // No change is ever reported for any other property, so its starting value would look constant.
        var metadata = property.Reference.Metadata;
        if (metadata is { IsIntercepted: false, IsDerived: false } || !property.HasHistory())
        {
            return;
        }

        // Before the value: read after it, the timestamp could belong to a newer value and replace that one in the history.
        var writtenAt = property.Reference.TryGetWriteTimestamp();
        if (TryGetValue(property) is not { } value || (writtenAt is null && !IsKnownWithoutTimestamp(property.Type, value)))
        {
            return;
        }

        _recorder.Record(property, writtenAt > knownSince ? writtenAt.Value : knownSince, value);
    }

    // A write before the subject has a context leaves no timestamp. Only a value that differs from the default of its property was
    // written for sure; the default can also mean that no device has reported a value yet.
    private static bool IsKnownWithoutTimestamp(Type propertyType, object value) =>
        !propertyType.IsValueType || Nullable.GetUnderlyingType(propertyType) is not null ||
        !value.Equals(RuntimeHelpers.GetUninitializedObject(propertyType));

    private static object? TryGetValue(RegisteredSubjectProperty property)
    {
        try
        {
            return property.GetValue();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A derived getter can throw while its inputs are incomplete; the value is recorded when it changes.
            return null;
        }
    }
}
