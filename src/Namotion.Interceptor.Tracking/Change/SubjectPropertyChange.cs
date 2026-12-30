using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Namotion.Interceptor.Tracking.Change.Performance;

namespace Namotion.Interceptor.Tracking.Change;

/// <summary>
/// A committed change of one property's value, with its old and new value.
/// </summary>
/// <remarks>
/// A struct of several fields: pass it between threads only through synchronization, such as a lock or a
/// concurrent collection. A copy that races with a write can combine fields of two changes.
/// </remarks>
public readonly struct SubjectPropertyChange : IEquatable<SubjectPropertyChange>
{
    // Discriminated union: either inline storage OR boxed holder (per value)
    private readonly InlineValueStorage _oldValueStorage;
    private readonly InlineValueStorage _newValueStorage;
    private readonly object? _oldBoxedHolder; // IBoxedValueHolder, string or null
    private readonly object? _newBoxedHolder; // IBoxedValueHolder, string or null

    [System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S107", Justification = "The private constructor explicitly initializes the complete immutable change state, including both inline and boxed value representations.")]
    private SubjectPropertyChange(
        PropertyReference property,
        ChangeOrigin origin,
        DateTimeOffset changedTimestamp,
        DateTimeOffset? receivedTimestamp,
        InlineValueStorage oldValueStorage,
        InlineValueStorage newValueStorage,
        object? oldBoxedHolder,
        object? newBoxedHolder,
        long revision)
    {
        Property = property;
        Origin = origin;
        ChangedTimestamp = changedTimestamp;
        ReceivedTimestamp = receivedTimestamp;
        _oldValueStorage = oldValueStorage;
        _newValueStorage = newValueStorage;
        _oldBoxedHolder = oldBoxedHolder;
        _newBoxedHolder = newBoxedHolder;
        Revision = revision;
    }

    public PropertyReference Property { get; }

    public ChangeOrigin Origin { get; }

    public DateTimeOffset ChangedTimestamp { get; }

    public DateTimeOffset? ReceivedTimestamp { get; }

    /// <summary>
    /// The writing subject's commit revision: monotonic per subject over committed writes, so two
    /// changes to the same subject are ordered by comparing it. Revisions of different subjects are
    /// NOT comparable. 0 means the change was constructed outside a terminal write.
    /// </summary>
    public long Revision { get; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SubjectPropertyChange Create<TValue>(
        PropertyReference property,
        ChangeOrigin origin,
        DateTimeOffset changedTimestamp,
        DateTimeOffset? receivedTimestamp,
        TValue oldValue,
        TValue newValue,
        long revision = 0)
    {
        // Fast path: inline storage, zero allocations.
        if (InlineValueStorage.CanStore<TValue>())
        {
            return new SubjectPropertyChange(
                property,
                origin,
                changedTimestamp,
                receivedTimestamp,
                InlineValueStorage.Create(oldValue),
                InlineValueStorage.Create(newValue),
                null,
                null,
                revision);
        }

        // Fast path: strings - store directly without wrapper (ZERO allocations)
        if (typeof(TValue) == typeof(string))
        {
            return new SubjectPropertyChange(
                property,
                origin,
                changedTimestamp,
                receivedTimestamp,
                default,
                default,
                oldValue,
                newValue,
                revision);
        }

        // Slow path: other reference types or large value types - TWO allocations (one per value)
        return new SubjectPropertyChange(
            property,
            origin,
            changedTimestamp,
            receivedTimestamp,
            default,
            default,
            new BoxedValueHolder<TValue>(oldValue),
            new BoxedValueHolder<TValue>(newValue),
            revision);
    }

    /// <summary>
    /// Reads the value the property had before this change.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>A value reads as the type the change was created with and as <see cref="object"/>.</item>
    /// <item>A value of a reference type other than <see cref="string"/>, such as a subject read as <see cref="IInterceptorSubject"/>, also reads as any type it is assignable to, and so does a nullable value type that does not fit inline (larger than 16 bytes or containing references), such as <see cref="Int128"/>?. Their null reads as null for any type that admits null.</item>
    /// <item>A value of <see cref="DateTime"/>, <see cref="TimeSpan"/>, <see cref="decimal"/>, <see cref="DateTimeOffset"/>, <see cref="Guid"/> or a primitive type other than <see cref="IntPtr"/> and <see cref="UIntPtr"/> also reads as its nullable form, and a non-null nullable of these types as its underlying type. A <see cref="decimal"/>, <see cref="DateTimeOffset"/> or <see cref="Guid"/>, nullable or not, also reads as any type it is assignable to, as when boxed, and a null one as null for any type that admits null.</item>
    /// </list>
    /// Any other read throws, such as an <see cref="int"/> read as an interface it implements: read the value as <see cref="object"/> and cast.
    /// </remarks>
    /// <exception cref="InvalidCastException">The value does not read as <typeparamref name="TValue"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TValue GetOldValue<TValue>()
    {
        if (!TryGetValue(_oldValueStorage, _oldBoxedHolder, out TValue value))
        {
            ThrowValueNotCastable("Old", Property.Name, _oldValueStorage.StoredType, _oldBoxedHolder, typeof(TValue));
        }

        return value;
    }

    /// <summary>
    /// Reads the value this change wrote, by the rules of <see cref="GetOldValue{TValue}"/>.
    /// </summary>
    /// <exception cref="InvalidCastException">The value does not read as <typeparamref name="TValue"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TValue GetNewValue<TValue>()
    {
        if (!TryGetValue(_newValueStorage, _newBoxedHolder, out TValue value))
        {
            ThrowValueNotCastable("New", Property.Name, _newValueStorage.StoredType, _newBoxedHolder, typeof(TValue));
        }

        return value;
    }

    // Kept out of the inlined getters: an interpolated message there would zero stack in every caller.
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowValueNotCastable(string valueKind, string propertyName, Type? storedType, object? boxedHolder, Type targetType)
    {
        throw new InvalidCastException($"{valueKind} value of property '{propertyName}' is of type '{storedType?.FullName ?? boxedHolder?.GetType().FullName ?? "null"}' and cannot be cast to '{targetType.FullName}'.");
    }

    /// <summary>
    /// Reads the property's value now, rather than the value captured when this change was created.
    /// Deliveries can arrive out of commit order under concurrent writes to the same property, so a
    /// consumer maintaining a derived view must use this instead of <see cref="GetNewValue{TValue}"/>,
    /// which describes one commit and can be superseded by the time it is delivered.
    /// </summary>
    /// <exception cref="InvalidCastException">The current value is not assignable to <typeparamref name="TValue"/>.</exception>
    public TValue GetCurrentValue<TValue>()
    {
        var value = Property.Metadata.GetValue?.Invoke(Property.Subject);
        if (value is TValue typed)
        {
            return typed;
        }

        if (value is null)
        {
            if (default(TValue) is null)
            {
                return default!;
            }

            throw new InvalidCastException(
                $"Current value of property '{Property.Name}' is null and cannot be cast to non-nullable '{typeof(TValue).FullName}'.");
        }

        throw new InvalidCastException(
            $"Current value of property '{Property.Name}' is of type '{value.GetType().FullName}' " +
            $"and cannot be cast to '{typeof(TValue).FullName}'.");
    }

    /// <summary>
    /// Reads the value the property had before this change, by the rules of <see cref="GetOldValue{TValue}"/>.
    /// </summary>
    /// <returns><c>false</c> where <see cref="GetOldValue{TValue}"/> would throw.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetOldValue<TValue>(out TValue value) =>
        TryGetValue(_oldValueStorage, _oldBoxedHolder, out value);

    /// <summary>
    /// Reads the value this change wrote, by the rules of <see cref="GetOldValue{TValue}"/>.
    /// </summary>
    /// <returns><c>false</c> where <see cref="GetNewValue{TValue}"/> would throw.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetNewValue<TValue>(out TValue value) =>
        TryGetValue(_newValueStorage, _newBoxedHolder, out value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetValue<TValue>(InlineValueStorage storage, object? boxedHolder, out TValue value)
    {
        // Fast path: inline storage (zero allocation retrieval)
        if (boxedHolder == null)
        {
            return TryGetInlineValue(in storage, out value);
        }

        // Fast path: direct string retrieval (strings stored without wrapper)
        if (typeof(TValue) == typeof(string) && boxedHolder is string)
        {
            value = (TValue)boxedHolder;
            return true;
        }

        // Fast path: boxed holder with interface dispatch (no reflection)
        if (boxedHolder is IBoxedValueHolder holder && holder.TryGetValue(out value))
        {
            return true;
        }

        // Support casting stored strings to object
        if (typeof(TValue) == typeof(object) && boxedHolder is string)
        {
            value = (TValue)boxedHolder;
            return true;
        }

        value = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetInlineValue<TValue>(in InlineValueStorage storage, out TValue value)
    {
        if (storage.TryGetValue(out value))
        {
            return true;
        }

        // Support casting to object (will box the value)
        if (typeof(TValue) == typeof(object))
        {
            value = (TValue)storage.GetValueBoxed()!;
            return true;
        }

        // An empty storage is a null string or a default change; any other null is a null decimal?,
        // DateTimeOffset? or Guid?. The type check first lets the JIT drop the block for value-typed reads.
        if (default(TValue) is null && storage.StoredType == null)
        {
            value = default!;
            return typeof(TValue) == typeof(string) || storage.IsNullWideValue;
        }

        if (InlineValueStorage.IsReferenceTarget<TValue>() &&
            storage.HoldsWideValue &&
            InlineValueStorage.IsAssignableFromWideValue<TValue>())
        {
            return InlineValueStorage.TryGetWideValueAsImplementedType(storage, out value);
        }

        return storage.TryGetNullableCounterpart(out value);
    }

    /// <summary>
    /// Merges this (earlier) change with a newer change to the same property.
    /// Keeps this change's old value and takes the newer change's new value,
    /// origin, and timestamps. Used during flush merging to preserve the correct
    /// diff baseline while reflecting the latest state. Copies the newer change's full
    /// <see cref="Origin"/> so a merged change keeps its kind and source. The newer change's
    /// <see cref="Revision"/> carries over as well, so a merged survivor stays comparable against
    /// further changes to the same subject.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SubjectPropertyChange MergeWithNewer(SubjectPropertyChange newerChange)
    {
        return new SubjectPropertyChange(
            Property,
            newerChange.Origin,
            newerChange.ChangedTimestamp,
            newerChange.ReceivedTimestamp,
            _oldValueStorage,
            newerChange._newValueStorage,
            _oldBoxedHolder,
            newerChange._newBoxedHolder,
            newerChange.Revision);
    }

    /// <summary>
    /// Copies this change carrying no revision, without re-boxing the values. A batch collapse uses this
    /// when it falls back to arrival position: the survivor is then chosen by arrival rather than by
    /// revision, so ranking a later commit against the revision it happens to carry could drop the very
    /// value the fallback selected, with nothing left in the batch still holding it.
    /// </summary>
    /// <remarks>
    /// For anyone collapsing a batch themselves rather than through the built-in processor. Use it
    /// whenever arrival order, not commit order, decided which change survived.
    /// <para>
    /// Scope it to changes on their way out to a sink. There a change carrying no revision is never
    /// dropped as superseded, so using it where it was not needed costs a redundant delivery rather than
    /// a value. Do <b>not</b> use it on a change that will be parked and later re-applied locally, for
    /// example into a retry queue: the same supersession check is what stops an older parked write from
    /// being restored over a newer local one, and a missing revision makes that check pass
    /// unconditionally, which loses the newer write instead.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SubjectPropertyChange WithoutRevision() =>
        new(Property,
            Origin,
            ChangedTimestamp,
            ReceivedTimestamp,
            _oldValueStorage,
            _newValueStorage,
            _oldBoxedHolder,
            _newBoxedHolder,
            revision: 0);

    /// <summary>
    /// Copies this change with a different origin, without re-boxing the values. A transaction writer
    /// uses this to mark an accepted change with the origin that confirmed it.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SubjectPropertyChange WithOrigin(ChangeOrigin origin) =>
        new(Property,
            origin,
            ChangedTimestamp,
            ReceivedTimestamp,
            _oldValueStorage,
            _newValueStorage,
            _oldBoxedHolder,
            _newBoxedHolder,
            Revision);

    /// <summary>
    /// Copies this change with its old and new values swapped, without re-boxing them, so applying the
    /// result undoes this change. Values keep the type they were stored with, so typed reads behave as
    /// they do on this change.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="WithOrigin"/> and <see cref="MergeWithNewer"/>, the result carries no
    /// <see cref="Revision"/>: it is a write to perform, not a commit that happened. Applying it commits
    /// with a revision of its own.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SubjectPropertyChange ToRollbackChange() =>
        new(Property,
            Origin,
            ChangedTimestamp,
            ReceivedTimestamp,
            _newValueStorage,
            _oldValueStorage,
            _newBoxedHolder,
            _oldBoxedHolder,
            revision: 0);

    /// <summary>
    /// Equality based on PropertyReference only for efficient HashSet/Dictionary usage.
    /// </summary>
    public bool Equals(SubjectPropertyChange other) => Property.Equals(other.Property);

    public override bool Equals(object? obj) => obj is SubjectPropertyChange other && Equals(other);

    public override int GetHashCode() => Property.GetHashCode();

    public static bool operator ==(SubjectPropertyChange left, SubjectPropertyChange right) => left.Equals(right);

    public static bool operator !=(SubjectPropertyChange left, SubjectPropertyChange right) => !left.Equals(right);
}
