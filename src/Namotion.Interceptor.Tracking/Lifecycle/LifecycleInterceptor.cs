using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Tracking.Derived;

namespace Namotion.Interceptor.Tracking.Lifecycle;

[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S1200", Justification = "The central orchestrator of attach, detach and derived property tracking for the graph; staying under the limit would take forwarder methods or rewriting framework collection code for the coupling count alone.")]
public class LifecycleInterceptor : IWriteInterceptor, ILifecycleInterceptor
{
    private readonly Dictionary<IInterceptorSubject, PropertyReferenceSet> _attachedSubjects = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PropertyReference, object?> _lastProcessedValues = new(PropertyReference.Comparer);

    // Counts the reconciliations and context detaches: nothing else replaces or removes last processed values, because a
    // subject is released from a property only inside one of them.
    private int _lastProcessedValuesVersion;

    [ThreadStatic]
    private static Stack<List<(IInterceptorSubject subject, PropertyReference property, object? index)>>? _listPool;

    [ThreadStatic]
    private static Stack<HashSet<IInterceptorSubject>>? _subjectHashSetPool;

    public LifecycleInterceptor()
    {
        SingleAttachment = [this];
        TrackingWriteObserver.EnsureRegistered();
    }

    /// <summary>The attachments of a subject that is attached to this interceptor only.</summary>
    internal LifecycleInterceptor[] SingleAttachment { get; }

    /// <summary>
    /// Raised when a subject is attached to the object graph.
    /// Handlers must be exception-free and fast (invoked inside lock).
    /// </summary>
    public event Action<SubjectLifecycleChange>? SubjectAttached;

    /// <summary>
    /// Raised when a subject is about to be detached from the object graph.
    /// Fires BEFORE ILifecycleHandler.HandleLifecycleChange (symmetric with SubjectAttached which fires AFTER).
    /// At this point, the full object graph is still accessible.
    /// Handlers must be exception-free and fast (invoked inside lock).
    /// </summary>
    public event Action<SubjectLifecycleChange>? SubjectDetaching;

    /// <summary>
    /// Runs <paramref name="whenAttached"/> while the subject is provably in this interceptor's object
    /// graph, holding the lock that serializes graph mutation for the duration, and reports whether it
    /// ran.
    /// </summary>
    /// <remarks>
    /// A callback rather than a plain predicate, because the answer is only usable while it still
    /// holds: a caller that reads membership and then acts on it has released the lock in between, and
    /// a graph mutation that lands in that gap makes the action land on the opposite answer. Anything
    /// derived from membership therefore has to be written here.
    /// <para>
    /// The callback runs under the lock that serializes graph mutation, so it must not block, must not
    /// mutate the graph, and must not wait on anything that does. It is re-entrant on the calling
    /// thread, so an <see cref="ILifecycleHandler"/> may reach this while being invoked. Changes of property writes
    /// it makes are announced, and the derived properties they affect recalculated, after the lock is released.
    /// </para>
    /// </remarks>
    /// <param name="subject">The subject.</param>
    /// <param name="whenAttached">Runs only if the subject is attached.</param>
    /// <returns>True when the subject was attached and the callback ran.</returns>
    public bool TryRunWhileAttached(IInterceptorSubject subject, Action whenAttached)
    {
        using var lifecycleLock = SubjectLifecycleAttachments.EnterLifecycleLock(isWriteReconciliation: false);
        lock (_attachedSubjects)
        {
            if (!_attachedSubjects.ContainsKey(subject))
            {
                return false;
            }

            whenAttached();
            return true;
        }
    }

    /// <summary>
    /// The property references that hold the subject now. Read only while this interceptor dispatches a lifecycle
    /// change, which holds its lock.
    /// </summary>
    internal PropertyReferenceSet GetPropertyReferences(IInterceptorSubject subject)
    {
        return _attachedSubjects.TryGetValue(subject, out var set) ? set : default;
    }

    public void AttachSubjectToContext(IInterceptorSubject subject)
    {
        using var lifecycleLock = SubjectLifecycleAttachments.EnterLifecycleLock(isWriteReconciliation: false);
        lock (_attachedSubjects)
        {
            using var suspension = SubjectLifecycleAttachments.SuspendDerivedRecording();
            var children = GetList();
            var isRoot = !_attachedSubjects.ContainsKey(subject);
            if (isRoot)
            {
                // Before the properties are read, so a write that lands afterwards finds the attachment, see
                // SubjectLifecycleAttachments.ReconcileMissedWrite.
                SubjectLifecycleAttachments.Add(subject, this);
            }

            var areChildrenAttached = false;
            try
            {
                areChildrenAttached = TryAttachChildren(subject, children);
                if (areChildrenAttached && isRoot)
                {
                    AttachToContext(subject, subject.Context);
                }
            }
            finally
            {
                ReturnList(children);

                // A handler of a child threw or released the root, after a child's registry handler may have
                // registered it.
                if (isRoot && !areChildrenAttached && !_attachedSubjects.ContainsKey(subject))
                {
                    // Not only Remove: the subject may have left its other graphs meanwhile, which left its derived
                    // properties to this one.
                    SubjectLifecycleAttachments.BeginDetach(subject, this).Dispose();
                    TrackingWriteObserver.OnGraphChanged(subject);
                }
            }
        }
    }

    /// <summary>
    /// Attaches the children of a subject, and returns false when a handler released the subject.
    /// </summary>
    private bool TryAttachChildren(
        IInterceptorSubject subject,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> children)
    {
        // Before the properties are read, because a read interceptor or a getter can write one that was read before.
        var version = _lastProcessedValuesVersion;
        if (!TrySeedLastProcessedValues(subject, children) || _lastProcessedValuesVersion != version)
        {
            return TryReconcileChildren(subject, children);
        }

        for (var i = 0; i < children.Count; i++)
        {
            var (child, property, index) = children[i];
            AttachToProperty(child, subject.Context, property, index);

            if (_lastProcessedValuesVersion != version)
            {
                // The detach of the subject removes its entries.
                return _lastProcessedValues.ContainsKey(property) && TryReconcileChildren(subject, children);
            }
        }

        return true;
    }

    /// <summary>
    /// Reads the structural properties of a subject and collects the children in them, and returns false when one was
    /// read before.
    /// </summary>
    private bool TrySeedLastProcessedValues(
        IInterceptorSubject subject,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> children)
    {
        foreach (var entry in subject.Properties)
        {
            var metadata = entry.Value;
            if (metadata is { IsIntercepted: true, GetValue: { } getValue } && metadata.Type.CanContainSubjects())
            {
                var property = new PropertyReference(subject, entry.Key);
                var value = getValue(subject);
                if (!_lastProcessedValues.TryAdd(property, value))
                {
                    return false;
                }

                FindSubjectsInProperty(property, value, children, null);
            }
        }

        return true;
    }

    /// <summary>
    /// Attaches the children of a subject whose properties were read before, property by property, and returns false when
    /// a handler released the subject.
    /// </summary>
    private bool TryReconcileChildren(
        IInterceptorSubject subject,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> children)
    {
        foreach (var (name, metadata) in subject.Properties)
        {
            if (metadata is not { IsIntercepted: true, GetValue: { } getValue } || !metadata.Type.CanContainSubjects())
            {
                continue;
            }

            var property = new PropertyReference(subject, name);
            var isAttached = TryReadChildren(property, getValue, children, out var value);
            var next = 0;
            while (isAttached && next < children.Count)
            {
                var (child, _, index) = children[next++];
                AttachToProperty(child, subject.Context, property, index);

                // The detach of the subject removes the entry, a write of the property replaces it. The write took the
                // children that are not attached yet for attached, so the new value is walked from the start.
                isAttached = _lastProcessedValues.TryGetValue(property, out var lastProcessed);
                if (isAttached && !ReferenceEquals(lastProcessed, value))
                {
                    isAttached = TryReadChildren(property, getValue, children, out value);
                    next = 0;
                }
            }

            if (!isAttached)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Makes the value of a property its entry and collects the children in it, and returns false when a handler
    /// released the subject.
    /// </summary>
    private bool TryReadChildren(
        PropertyReference property,
        Func<IInterceptorSubject, object?> getValue,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> children,
        out object? value)
    {
        value = getValue(property.Subject);
        if (!_lastProcessedValues.TryAdd(property, value))
        {
            ReconcileProperty(property, value);
            if (!_lastProcessedValues.ContainsKey(property))
            {
                return false;
            }
        }

        children.Clear();
        FindSubjectsInProperty(property, value, children, null);
        return true;
    }

    public void DetachSubjectFromContext(IInterceptorSubject subject)
    {
        var collectedSubjects = GetList();
        using var lifecycleLock = SubjectLifecycleAttachments.EnterLifecycleLock(isWriteReconciliation: false);
        try
        {
            lock (_attachedSubjects)
            {
                using var suspension = SubjectLifecycleAttachments.SuspendDerivedRecording();
                _lastProcessedValuesVersion++;

                // A root whose children still attach: attached first, so that the handlers that already know it as the
                // parent of a child see it leave.
                if (!_attachedSubjects.ContainsKey(subject) && SubjectLifecycleAttachments.Contains(subject, this))
                {
                    AttachToContext(subject, subject.Context);
                }

                TakeSubjectsInProperties(subject, collectedSubjects);

                foreach (var child in collectedSubjects)
                {
                    DetachFromProperty(child.subject, subject.Context, child.property, child.index);
                }

                DetachFromContext(subject, subject.Context);
            }
        }
        finally
        {
            ReturnList(collectedSubjects);
        }
    }

    /// <summary>
    /// Attaches a subject directly to a context (root subject, no property reference).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AttachToContext(IInterceptorSubject subject, IInterceptorSubjectContext context)
    {
        var isFirstAttach = _attachedSubjects.TryAdd(subject, default);
        if (!isFirstAttach)
        {
            return;
        }

        var count = subject.GetReferenceCount();
        var change = new SubjectLifecycleChange
        {
            Subject = subject,
            ReferenceCount = count,
            IsContextAttach = true
        };

        var properties = subject.Properties.Keys;
        try
        {
            InvokeAddedLifecycleHandlers(subject, context, change);
        }
        finally
        {
            TrackingWriteObserver.OnGraphChanged(subject);
        }

        SubjectAttached?.Invoke(change);
        foreach (var propertyName in properties)
        {
            subject.AttachSubjectProperty(new PropertyReference(subject, propertyName));
        }
    }

    /// <summary>
    /// Attaches a subject via a property reference.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AttachToProperty(IInterceptorSubject subject, IInterceptorSubjectContext context,
        PropertyReference property, object? index)
    {
        ref var set = ref CollectionsMarshal.GetValueRefOrAddDefault(_attachedSubjects, subject, out var existed);
        var isFirstAttach = !existed;
        if (!set.Add(property))
        {
            return;
        }

        if (isFirstAttach)
        {
            SubjectLifecycleAttachments.Add(subject, this);
        }

        var count = subject.IncrementReferenceCount();
        var change = new SubjectLifecycleChange
        {
            Subject = subject,
            Property = property,
            Index = index,
            ReferenceCount = count,
            IsContextAttach = isFirstAttach,
            IsPropertyReferenceAdded = true,
            Interceptor = this
        };

        var properties = subject.Properties.Keys;
        try
        {
            InvokeAddedLifecycleHandlers(subject, context, change);
        }
        finally
        {
            TrackingWriteObserver.OnGraphChanged(subject, property.Subject);
        }

        if (isFirstAttach)
        {
            SubjectAttached?.Invoke(change);

            foreach (var propertyName in properties)
            {
                subject.AttachSubjectProperty(new PropertyReference(subject, propertyName));
            }
        }
    }
    
    private static void InvokeAddedLifecycleHandlers(IInterceptorSubject subject, IInterceptorSubjectContext context, SubjectLifecycleChange change)
    {
        var array = context.GetServices<ILifecycleHandler>();
        for (var index = 0; index < array.Length; index++)
        {
            var handler = array[index];
            handler.HandleLifecycleChange(change);
        }

        if (subject is ILifecycleHandler subjectHandler)
        {
            subjectHandler.HandleLifecycleChange(change);
        }
    }

    /// <summary>
    /// Detaches a subject from a context (root subject, no property reference).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DetachFromContext(IInterceptorSubject subject, IInterceptorSubjectContext context)
    {
        if (!_attachedSubjects.Remove(subject))
        {
            return;
        }

        using (SubjectLifecycleAttachments.BeginDetach(subject, this))
        {
            foreach (var entry in subject.Properties)
            {
                var property = new PropertyReference(subject, entry.Key);
                if (entry.Value is { IsIntercepted: true } && entry.Value.Type.CanContainSubjects())
                    _lastProcessedValues.Remove(property);

                subject.DetachSubjectProperty(property);
            }
        }

        var count = subject.GetReferenceCount();
        var change = new SubjectLifecycleChange
        {
            Subject = subject,
            ReferenceCount = count,
            IsContextDetach = true
        };

        try
        {
            SubjectDetaching?.Invoke(change);
            InvokeRemovedLifecycleHandlers(subject, context, change);
        }
        finally
        {
            TrackingWriteObserver.OnGraphChanged(subject);
        }
    }

    /// <summary>
    /// Detaches a subject from a property reference.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void DetachFromProperty(
        IInterceptorSubject subject, IInterceptorSubjectContext context,
        PropertyReference property, object? index)
    {
        ref var set = ref CollectionsMarshal.GetValueRefOrNullRef(_attachedSubjects, subject);
        if (Unsafe.IsNullRef(ref set) || !set.Remove(property))
        {
            return;
        }

        var isLastDetach = set.IsEmpty;

        // Collect children and clean up in a single pass over properties
        List<(IInterceptorSubject subject, PropertyReference property, object? index)>? children = null;
        if (isLastDetach)
        {
            _attachedSubjects.Remove(subject);
            children = DetachSubjectProperties(subject);
        }

        var count = subject.DecrementReferenceCount();
        var change = new SubjectLifecycleChange
        {
            Subject = subject,
            Property = property,
            Index = index,
            ReferenceCount = count,
            IsPropertyReferenceRemoved = true,
            IsContextDetach = isLastDetach,
            Interceptor = this
        };

        try
        {
            if (isLastDetach)
            {
                SubjectDetaching?.Invoke(change);
            }

            InvokeRemovedLifecycleHandlers(subject, context, change);
        }
        finally
        {
            TrackingWriteObserver.OnGraphChanged(subject, property.Subject);
        }

        if (children is not null)
        {
            foreach (var child in children)
            {
                DetachFromProperty(child.subject, context, child.property, child.index);
            }

            ReturnList(children);
        }
    }

    private List<(IInterceptorSubject subject, PropertyReference property, object? index)>? DetachSubjectProperties(
        IInterceptorSubject subject)
    {
        using var detach = SubjectLifecycleAttachments.BeginDetach(subject, this);
        List<(IInterceptorSubject subject, PropertyReference property, object? index)>? children = null;
        foreach (var entry in subject.Properties)
        {
            var subjectProperty = new PropertyReference(subject, entry.Key);

            var metadata = entry.Value;

            // Use _lastProcessedValues (what was actually attached) instead of the backing
            // store, which may contain unattached children from a concurrent next() call.
            if (metadata is { IsIntercepted: true } && metadata.Type.CanContainSubjects() &&
                _lastProcessedValues.Remove(subjectProperty, out var lastProcessed) && lastProcessed is not null)
            {
                children ??= GetList();
                FindSubjectsInProperty(subjectProperty, lastProcessed, children, null);
            }

            subject.DetachSubjectProperty(subjectProperty);
        }

        return children;
    }

    private static void InvokeRemovedLifecycleHandlers(IInterceptorSubject subject, IInterceptorSubjectContext context, SubjectLifecycleChange change)
    {
        if (subject is ILifecycleHandler subjectHandler)
        {
            subjectHandler.HandleLifecycleChange(change);
        }

        var array = context.GetServices<ILifecycleHandler>();
        for (var index = 0; index < array.Length; index++)
        {
            var handler = array[index];
            handler.HandleLifecycleChange(change);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Re-entrant for different properties (lock is re-entrant, each property has its own
    /// <c>_lastProcessedValues</c> entry). Handlers must NOT write to the same property
    /// that is currently being reconciled, because this would corrupt the reconciliation baseline.
    /// </remarks>
    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        next(ref context);

        var metadata = context.Property.Metadata;

        // A non-intercepted property stores nothing, so it owns no subject, yet derived notifications still
        // publish through this chain. The attach scan and both detach paths already skip these properties.
        if (!metadata.IsIntercepted || !metadata.Type.CanContainSubjects<TProperty>())
        {
            return;
        }

        using var lifecycleLock = SubjectLifecycleAttachments.EnterLifecycleLock(isWriteReconciliation: true);
        lock (_attachedSubjects)
        {
            using var suspension = SubjectLifecycleAttachments.SuspendDerivedRecording();

            // Read the actual backing store value to handle concurrent writes correctly.
            // context.NewValue may differ from the backing store if another thread
            // overwrote the property between our next() call and lock acquisition.
            var getValue = metadata.GetValue;
            var newValue = getValue is not null
                ? getValue(context.Property.Subject)
                : context.NewValue;

            ReconcileProperty(context.Property, newValue);
        }
    }

    /// <summary>
    /// Reconciles a landed write that may not have passed this interceptor because the subject attached meanwhile.
    /// </summary>
    internal void ReconcileMissedWrite(PropertyReference property, Func<IInterceptorSubject, object?> getValue)
    {
        using var lifecycleLock = SubjectLifecycleAttachments.EnterLifecycleLock(isWriteReconciliation: true);
        lock (_attachedSubjects)
        {
            // Without an entry, an attach on this thread (a handler made the write) has not read the property yet.
            // It reads this value itself, once the subject has the context whose handlers attach the child.
            if (_lastProcessedValues.ContainsKey(property))
            {
                using var suspension = SubjectLifecycleAttachments.SuspendDerivedRecording();
                ReconcileProperty(property, getValue(property.Subject));
            }
        }
    }

    private void ReconcileProperty(PropertyReference property, object? newValue)
    {
        // The subject left this graph before the write reconciles, and its context may be another graph's by now, whose
        // handlers must not run for this write. Or it is a root whose attach reads the property later, unless a handler
        // added the property during that attach.
        if (!_lastProcessedValues.TryGetValue(property, out var lastProcessed) &&
            !_attachedSubjects.ContainsKey(property.Subject))
        {
            return;
        }

        if (!ReferenceEquals(lastProcessed, newValue) &&
            !(IsScalarValue(lastProcessed) && IsScalarValue(newValue)))
        {
            ReconcilePropertySubjects(property, lastProcessed, newValue);
        }
    }

    private static bool IsScalarValue(object? value)
    {
        // Null transitions still need reconciliation to update the stored baseline.
        return value is not (null or IInterceptorSubject or IEnumerable) || value is string;
    }

    private void ReconcilePropertySubjects(PropertyReference writtenProperty, object? lastProcessed, object? newValue)
    {
        _lastProcessedValuesVersion++;
        var oldCollectedSubjects = GetList();
        var newCollectedSubjects = GetList();
        var oldTouchedSubjects = GetSubjectHashSet();
        var newTouchedSubjects = GetSubjectHashSet();

        try
        {
            FindSubjectsInProperty(writtenProperty, lastProcessed, oldCollectedSubjects, oldTouchedSubjects);
            FindSubjectsInProperty(writtenProperty, newValue, newCollectedSubjects, newTouchedSubjects);

            // Detach in reverse order so that collection children are removed from the end first.
            // RemoveChild searches backwards to match this order for O(1) per removal.
            for (var i = oldCollectedSubjects.Count - 1; i >= 0; i--)
            {
                var (subject, property, index) = oldCollectedSubjects[i];
                if (!newTouchedSubjects.Contains(subject))
                {
                    DetachFromProperty(subject, writtenProperty.Subject.Context, property, index);
                }
            }

            for (var i = 0; i < newCollectedSubjects.Count; i++)
            {
                var (subject, property, index) = newCollectedSubjects[i];
                if (!oldTouchedSubjects.Contains(subject))
                {
                    AttachToProperty(subject, writtenProperty.Subject.Context, property, index);
                }
            }

            // The detach of a subject removes its entries, so a missing entry means that a handler of the reconciliation
            // detached the parent, or that the property was added after the attach.
            ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(_lastProcessedValues, writtenProperty);
            if (!Unsafe.IsNullRef(ref entry))
            {
                entry = newValue;
            }
            else if (_attachedSubjects.ContainsKey(writtenProperty.Subject))
            {
                _lastProcessedValues.Add(writtenProperty, newValue);
            }
            else
            {
                // Undo: detach the orphaned children.
                DetachOrphanedSubjects(writtenProperty.Subject.Context, newCollectedSubjects, oldTouchedSubjects);
                return;
            }

            // Report kept subjects whose key or position changed. A write between two single references
            // keeps no subject, since writing the same one again returns early. The refresh uses
            // newTouchedSubjects up, so nothing may read the set after it.
            if (lastProcessed is IEnumerable || newValue is IEnumerable)
            {
                ChildIndexRefresher.RefreshMovedChildren(writtenProperty,
                    oldCollectedSubjects, newCollectedSubjects, oldTouchedSubjects, newTouchedSubjects);
            }
        }
        finally
        {
            ReturnList(oldCollectedSubjects);
            ReturnList(newCollectedSubjects);
            ReturnSubjectHashSet(oldTouchedSubjects);
            ReturnSubjectHashSet(newTouchedSubjects);
        }
    }

    private void DetachOrphanedSubjects(IInterceptorSubjectContext context,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> newCollectedSubjects,
        HashSet<IInterceptorSubject> oldTouchedSubjects)
    {
        for (var i = 0; i < newCollectedSubjects.Count; i++)
        {
            var (subject, property, index) = newCollectedSubjects[i];
            if (!oldTouchedSubjects.Contains(subject))
            {
                DetachFromProperty(subject, context, property, index);
            }
        }
    }

    /// <summary>
    /// Collects the subjects in the last processed values of a subject that is detached from its context.
    /// </summary>
    private void TakeSubjectsInProperties(IInterceptorSubject subject,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> collectedSubjects)
    {
        // An attached root keeps its entries until DetachFromContext: a handler of a detached child can write its properties.
        var isAttached = _attachedSubjects.ContainsKey(subject);
        foreach (var entry in subject.Properties)
        {
            var metadata = entry.Value;
            if (metadata.IsIntercepted && metadata.Type.CanContainSubjects())
            {
                var property = new PropertyReference(subject, entry.Key);
                object? lastProcessed;
                var hasEntry = isAttached
                    ? _lastProcessedValues.TryGetValue(property, out lastProcessed)
                    : _lastProcessedValues.Remove(property, out lastProcessed);

                // Without an entry the last property reference was released before, and its handlers remove the context
                // now: the children in the backing store detach while their parent still reaches the graph.
                var value = hasEntry ? lastProcessed : metadata.GetValue?.Invoke(subject);
                FindSubjectsInProperty(property, value, collectedSubjects, null);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FindSubjectsInProperty(PropertyReference property,
        object? value,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> collectedSubjects,
        HashSet<IInterceptorSubject>? touchedSubjects)
    {
        // Hot paths (IDictionary, ICollection) come before string/IEnumerable so common
        // writes don't pay extra type checks. The IEnumerable case at the end handles read-only
        // types that implement neither ICollection nor IDictionary (e.g. custom IReadOnlyList /
        // IReadOnlyDictionary wrappers that opt out of the non-generic container interfaces).
        switch (value)
        {
            case null:
                return;

            case IInterceptorSubject subject:
                touchedSubjects?.Add(subject);
                collectedSubjects.Add((subject, property, null));
                return;

            case IDictionary dictionary:
                FindSubjectsInDictionary(property, dictionary, collectedSubjects, touchedSubjects);
                return;

            case ICollection collection:
            {
                var i = 0;
                foreach (var item in collection)
                {
                    if (item is IInterceptorSubject subjectItem)
                    {
                        touchedSubjects?.Add(subjectItem);
                        collectedSubjects.Add((subjectItem, property, i));
                    }
                    i++;
                }
                return;
            }

            case string:
                return;

            case IEnumerable enumerable:
                FindSubjectsInEnumerable(property, enumerable, collectedSubjects, touchedSubjects);
                return;
        }
    }

    private static void FindSubjectsInDictionary(PropertyReference property, IDictionary dictionary,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> collectedSubjects,
        HashSet<IInterceptorSubject>? touchedSubjects)
    {
        // IDictionaryEnumerator hands out key and value separately, where foreach
        // would box a DictionaryEntry per entry.
        var enumerator = dictionary.GetEnumerator();
        try
        {
            while (enumerator.MoveNext())
            {
                if (enumerator.Value is IInterceptorSubject subjectItem)
                {
                    touchedSubjects?.Add(subjectItem);
                    collectedSubjects.Add((subjectItem, property, enumerator.Key));
                }
            }
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
    }

    private static void FindSubjectsInEnumerable(PropertyReference property, IEnumerable enumerable,
        List<(IInterceptorSubject subject, PropertyReference property, object? index)> collectedSubjects,
        HashSet<IInterceptorSubject>? touchedSubjects)
    {
        // A pair carries its key, but a dictionary type is free to enumerate as its values
        // instead, and a broad declaration (object, plain interface) never classifies as a
        // dictionary, so the value's own type has to answer when the declared one cannot.
        var isKeyed = property.Metadata.Type.IsSubjectDictionaryType() ||
                      enumerable.GetType().IsSubjectDictionaryType();
        var index = 0;
        foreach (var item in enumerable)
        {
            if (isKeyed && item is not null &&
                SubjectLookup.TryGetSubjectFromKeyValuePair(item, out var key, out var keyedItem))
            {
                touchedSubjects?.Add(keyedItem);
                collectedSubjects.Add((keyedItem, property, key));
            }
            else if (item is IInterceptorSubject subjectItem)
            {
                touchedSubjects?.Add(subjectItem);
                collectedSubjects.Add((subjectItem, property, index));
            }
            index++;
        }
    }

    #region  Performance

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static List<(IInterceptorSubject subject, PropertyReference property, object? index)> GetList()
    {
        _listPool ??= new Stack<List<(IInterceptorSubject, PropertyReference, object?)>>();
        return _listPool.Count > 0 ? _listPool.Pop() : new List<(IInterceptorSubject, PropertyReference, object?)>(8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static HashSet<IInterceptorSubject> GetSubjectHashSet()
    {
        _subjectHashSetPool ??= new Stack<HashSet<IInterceptorSubject>>();
        return _subjectHashSetPool.Count > 0 ? _subjectHashSetPool.Pop() : new HashSet<IInterceptorSubject>(8, ReferenceEqualityComparer.Instance);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReturnList(List<(IInterceptorSubject, PropertyReference, object?)> list)
    {
        list.Clear();
        _listPool ??= new Stack<List<(IInterceptorSubject, PropertyReference, object?)>>();
        _listPool.Push(list);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReturnSubjectHashSet(HashSet<IInterceptorSubject> hashSet)
    {
        hashSet.Clear();
        _subjectHashSetPool ??= new Stack<HashSet<IInterceptorSubject>>();
        _subjectHashSetPool.Push(hashSet);
    }

    #endregion
}
