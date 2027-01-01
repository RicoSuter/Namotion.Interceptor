using System.Collections.Concurrent;
using HomeBlaze.History.Abstractions;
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

    // The time from which on the current values of a subject are known.
    private readonly ConcurrentDictionary<IInterceptorSubject, DateTimeOffset> _pending = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Takes note of all attached subjects and of every subject that is attached from now on.
    /// </summary>
    /// <param name="context">The context of the graph, with lifecycle tracking and a registry.</param>
    /// <param name="recorder">The recorder of the store, whose coverage and change subscription have already started.</param>
    /// <param name="getUtcNow">The clock of the store.</param>
    public HistoryStartingValueRecorder(IInterceptorSubjectContext context, HistoryChangeRecorder recorder, Func<DateTimeOffset> getUtcNow)
    {
        _recorder = recorder;
        _getUtcNow = getUtcNow;
        _lifecycle = context.GetService<LifecycleInterceptor>();

        // Subscribed first, so that no subject is missed that is attached in between.
        _lifecycle.SubjectAttached += OnSubjectAttached;

        var now = getUtcNow();
        foreach (var subject in context.GetService<ISubjectRegistry>().KnownSubjects.Keys)
        {
            _pending.TryAdd(subject, now);
        }
    }

    /// <summary>
    /// Records the values of the subjects that are new since the last call. A subject without a path waits until it has one.
    /// </summary>
    /// <param name="maximumCount">The number of values after which the call stops with the current subject.</param>
    /// <returns>True when it stopped before the last subject, so that the caller can persist the values and call again.</returns>
    public bool RecordPending(int maximumCount = int.MaxValue)
    {
        var count = 0;
        foreach (var pending in _pending)
        {
            if (count >= maximumCount)
            {
                return true;
            }

            // Takes the lock of the graph, so a subject whose attach is still in progress is complete afterwards.
            var isAttached = _lifecycle.TryRunWhileAttached(pending.Key, static () => { });
            if (isAttached && !_recorder.HasPath(pending.Key))
            {
                // A subject can be created with the context of the graph and get its place in the tree later, which is no attach.
                // Until then its path may belong to another subject, so its values count from here on.
                _pending.TryUpdate(pending.Key, _getUtcNow(), pending.Value);
            }
            else if (_pending.TryRemove(pending) && isAttached && pending.Key.TryGetRegisteredSubject() is { } subject)
            {
                count += RecordSubject(subject, pending.Value);
            }
        }

        return false;
    }

    /// <inheritdoc />
    public void Dispose() => _lifecycle.SubjectAttached -= OnSubjectAttached;

    // Runs inside the lock of the graph, so it only takes note.
    private void OnSubjectAttached(SubjectLifecycleChange change) => _pending[change.Subject] = _getUtcNow();

    private int RecordSubject(RegisteredSubject subject, DateTimeOffset knownSince)
    {
        _recorder.SetStart(subject.Subject, knownSince);

        var count = 0;
        foreach (var property in subject.Properties)
        {
            try
            {
                count += TryRecordProperty(property, knownSince) ? 1 : 0;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A derived getter can throw while its inputs are incomplete. The value is recorded when it changes.
            }
        }

        return count;
    }

    private bool TryRecordProperty(RegisteredSubjectProperty property, DateTimeOffset knownSince)
    {
        // No change is ever reported for any other property, so its starting value would look constant.
        var metadata = property.Reference.Metadata;
        if (metadata is { IsIntercepted: false, IsDerived: false } || !property.HasHistory())
        {
            return false;
        }

        // Read again after a write in between, so that the timestamp belongs to the value.
        DateTimeOffset? writtenAt;
        object? value;
        do
        {
            writtenAt = property.Reference.TryGetWriteTimestamp();
            value = property.GetValue();
        }
        while (writtenAt != property.Reference.TryGetWriteTimestamp());

        // A derived property has a timestamp since its attach, and a write before the subject has a context leaves none. Only a value
        // that differs from the default was then set for sure; the default can also mean that no device has reported a value yet.
        var isWritten = writtenAt is not null && !metadata.IsDerived;
        if (value is null || (!isWritten && !DiffersFromDefault(property.Type, value)))
        {
            return false;
        }

        // A source can report a time in the future, and until then the value would be unknown.
        _recorder.Record(property, writtenAt > knownSince && writtenAt <= _getUtcNow() ? writtenAt.Value : knownSince, value);
        return true;
    }

    private static bool DiffersFromDefault(Type propertyType, object value) =>
        !value.Equals(propertyType.IsValueType ? Activator.CreateInstance(propertyType) : null);
}
