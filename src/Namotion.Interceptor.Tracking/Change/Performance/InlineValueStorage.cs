using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Namotion.Interceptor.Tracking.Change.Performance;

/// <summary>
/// Inline storage for small value types (primitives, small structs) to avoid boxing. A decimal?,
/// DateTimeOffset? or Guid? is stored unwrapped: a value as its underlying type, null as a marker in the data
/// with no <see cref="StoredType"/>.
/// Uses unsafe code to store values directly in the struct without heap allocation.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
internal readonly struct InlineValueStorage
{
    private static readonly ConcurrentDictionary<Type, Func<InlineValueStorage, object>> BoxingDelegates = new();

    public const int MaxSize = 16; // 16 bytes per value (covers decimal, DateTime, DateTimeOffset, Guid, etc.)

    [FieldOffset(0)] private readonly long _valueData0;
    [FieldOffset(8)] private readonly long _valueData1;
    [FieldOffset(16)] private readonly Type? _storedType;

    private const long NullMarker = 1;

    public Type? StoredType => _storedType;

    /// <summary>
    /// Whether a null decimal?, DateTimeOffset? or Guid? is stored, unlike a default storage.
    /// </summary>
    public bool IsNullWideValue => _storedType == null && _valueData0 == NullMarker;

    /// <summary>
    /// Whether a decimal, DateTimeOffset or Guid is stored, which a non-null nullable of them is too.
    /// </summary>
    public bool HoldsWideValue =>
        _storedType == typeof(decimal) || _storedType == typeof(DateTimeOffset) || _storedType == typeof(Guid);

    /// <summary>
    /// Whether <see cref="Create{TValue}"/> accepts <typeparamref name="TValue"/>. Folds to a JIT-time constant.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool CanStore<TValue>() =>
        IsWideNullable<TValue>() || FitsInline<TValue>();

    // Must list exactly the nullables that Create and TryGetValue dispatch on.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWideNullable<TValue>() =>
        typeof(TValue) == typeof(decimal?) ||
        typeof(TValue) == typeof(DateTimeOffset?) ||
        typeof(TValue) == typeof(Guid?);

    // Memory-safety invariants for a raw write: no references, neither TValue itself nor contained ones
    // (the long fields are not GC-scanned, so a hidden reference could dangle), and SizeOf <= MaxSize
    // (a larger write would overwrite the GC-tracked Type field at offset 16).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool FitsInline<TValue>() =>
        !RuntimeHelpers.IsReferenceOrContainsReferences<TValue>() &&
        Unsafe.SizeOf<TValue>() <= MaxSize;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static InlineValueStorage Create<TValue>(TValue value)
    {
        // Nullables of 16-byte types exceed MaxSize only by their HasValue flag, so they are stored unwrapped.
        // The (T?)(object?) casts fold away for a matching TValue; do not replace them with Unsafe.As on the
        // parameter, which adds a stack copy on every path.
        if (typeof(TValue) == typeof(decimal?)) return CreateFromNullable((decimal?)(object?)value);
        if (typeof(TValue) == typeof(DateTimeOffset?)) return CreateFromNullable((DateTimeOffset?)(object?)value);
        if (typeof(TValue) == typeof(Guid?)) return CreateFromNullable((Guid?)(object?)value);

        // Other types belong in BoxedValueHolder. The check folds to a JIT constant: valid types pay
        // nothing, an invalid caller fails fast in every configuration.
        if (!FitsInline<TValue>())
        {
            ThrowUnsupportedType<TValue>();
        }

        var storage = new InlineValueStorage();
        Unsafe.AsRef(in storage._storedType) = typeof(TValue);
        Unsafe.WriteUnaligned(ref Unsafe.As<long, byte>(ref Unsafe.AsRef(in storage._valueData0)), value);
        return storage;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetValue<TValue>(out TValue value)
    {
        if (typeof(TValue) == typeof(decimal?)) return TryGetAsNullable<decimal, TValue>(out value);
        if (typeof(TValue) == typeof(DateTimeOffset?)) return TryGetAsNullable<DateTimeOffset, TValue>(out value);
        if (typeof(TValue) == typeof(Guid?)) return TryGetAsNullable<Guid, TValue>(out value);

        if (_storedType == typeof(TValue))
        {
            value = Unsafe.ReadUnaligned<TValue>(ref Unsafe.As<long, byte>(ref Unsafe.AsRef(in _valueData0)));
            return true;
        }

        value = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static InlineValueStorage CreateFromNullable<T>(T? value) where T : struct
    {
        if (value.HasValue)
        {
            return Create(value.GetValueOrDefault());
        }

        var storage = new InlineValueStorage();
        Unsafe.AsRef(in storage._valueData0) = NullMarker;
        return storage;
    }

    // Reads a value of T, or a stored null, as T?.
    // Callers must pass TValue == T?: the Unsafe.As reinterprets without a check.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetAsNullable<T, TValue>(out TValue value) where T : struct
    {
        if (TryGetValue(out T underlying))
        {
            T? nullable = underlying;
            value = Unsafe.As<T?, TValue>(ref nullable);
            return true;
        }

        value = default!;
        return IsNullWideValue;
    }

    /// <summary>
    /// Whether <typeparamref name="TValue"/> is a reference type other than object. Folds to a JIT-time constant
    /// outside shared generic code.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsReferenceTarget<TValue>() =>
        !typeof(TValue).IsValueType && typeof(TValue) != typeof(object);

    /// <summary>
    /// Whether decimal, DateTimeOffset or Guid can be cast to <typeparamref name="TValue"/>, such as an interface
    /// they implement. Folds to a JIT-time constant outside shared generic code, where callers should check
    /// <see cref="HoldsWideValue"/> first.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsAssignableFromWideValue<TValue>() =>
        typeof(TValue).IsAssignableFrom(typeof(decimal)) ||
        typeof(TValue).IsAssignableFrom(typeof(DateTimeOffset)) ||
        typeof(TValue).IsAssignableFrom(typeof(Guid));

    /// <summary>
    /// Reads a stored decimal, DateTimeOffset or Guid (<see cref="HoldsWideValue"/>) as a type it can be cast to,
    /// such as an interface it implements. Boxes the value. Not inlined: only reads as such a type reach it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryGetWideValueAsImplementedType<TValue>(InlineValueStorage storage, out TValue value)
    {
        if (storage.GetValueBoxed() is TValue implemented)
        {
            value = implemented;
            return true;
        }

        value = default!;
        return false;
    }

    /// <summary>
    /// Reads a stored value of a primitive type other than IntPtr and UIntPtr, <see cref="DateTime"/> or <see cref="TimeSpan"/> as its
    /// nullable form, and a non-null stored nullable of these types as its underlying type. Call it after
    /// <see cref="TryGetValue{TValue}"/> failed. Folds to nothing for any other <typeparamref name="TValue"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetNullableCounterpart<TValue>(out TValue value)
    {
        if (default(TValue) is null)
        {
            return TryGetAsWrappedInteger(out value) || TryGetAsWrappedOther(out value);
        }

        return TryGetAsUnwrappedInteger(out value) || TryGetAsUnwrappedOther(out value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetAsWrappedInteger<TValue>(out TValue value)
    {
        if (typeof(TValue) == typeof(int?)) return TryGetWrapped<int, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(long?)) return TryGetWrapped<long, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(short?)) return TryGetWrapped<short, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(byte?)) return TryGetWrapped<byte, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(uint?)) return TryGetWrapped<uint, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(ulong?)) return TryGetWrapped<ulong, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(ushort?)) return TryGetWrapped<ushort, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(sbyte?)) return TryGetWrapped<sbyte, TValue>(_storedType, _valueData0, out value);

        value = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetAsWrappedOther<TValue>(out TValue value)
    {
        if (typeof(TValue) == typeof(double?)) return TryGetWrapped<double, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(float?)) return TryGetWrapped<float, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(bool?)) return TryGetWrapped<bool, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(char?)) return TryGetWrapped<char, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(DateTime?)) return TryGetWrapped<DateTime, TValue>(_storedType, _valueData0, out value);
        if (typeof(TValue) == typeof(TimeSpan?)) return TryGetWrapped<TimeSpan, TValue>(_storedType, _valueData0, out value);

        value = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetAsUnwrappedInteger<TValue>(out TValue value)
    {
        if (typeof(TValue) == typeof(int)) return TryGetUnwrapped<int, TValue>(_storedType, _valueData0, NullableValueData1<int>(), out value);
        if (typeof(TValue) == typeof(long)) return TryGetUnwrapped<long, TValue>(_storedType, _valueData0, NullableValueData1<long>(), out value);
        if (typeof(TValue) == typeof(short)) return TryGetUnwrapped<short, TValue>(_storedType, _valueData0, NullableValueData1<short>(), out value);
        if (typeof(TValue) == typeof(byte)) return TryGetUnwrapped<byte, TValue>(_storedType, _valueData0, NullableValueData1<byte>(), out value);
        if (typeof(TValue) == typeof(uint)) return TryGetUnwrapped<uint, TValue>(_storedType, _valueData0, NullableValueData1<uint>(), out value);
        if (typeof(TValue) == typeof(ulong)) return TryGetUnwrapped<ulong, TValue>(_storedType, _valueData0, NullableValueData1<ulong>(), out value);
        if (typeof(TValue) == typeof(ushort)) return TryGetUnwrapped<ushort, TValue>(_storedType, _valueData0, NullableValueData1<ushort>(), out value);
        if (typeof(TValue) == typeof(sbyte)) return TryGetUnwrapped<sbyte, TValue>(_storedType, _valueData0, NullableValueData1<sbyte>(), out value);

        value = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetAsUnwrappedOther<TValue>(out TValue value)
    {
        if (typeof(TValue) == typeof(double)) return TryGetUnwrapped<double, TValue>(_storedType, _valueData0, NullableValueData1<double>(), out value);
        if (typeof(TValue) == typeof(float)) return TryGetUnwrapped<float, TValue>(_storedType, _valueData0, NullableValueData1<float>(), out value);
        if (typeof(TValue) == typeof(bool)) return TryGetUnwrapped<bool, TValue>(_storedType, _valueData0, NullableValueData1<bool>(), out value);
        if (typeof(TValue) == typeof(char)) return TryGetUnwrapped<char, TValue>(_storedType, _valueData0, NullableValueData1<char>(), out value);
        if (typeof(TValue) == typeof(DateTime)) return TryGetUnwrapped<DateTime, TValue>(_storedType, _valueData0, NullableValueData1<DateTime>(), out value);
        if (typeof(TValue) == typeof(TimeSpan)) return TryGetUnwrapped<TimeSpan, TValue>(_storedType, _valueData0, NullableValueData1<TimeSpan>(), out value);

        value = default!;
        return false;
    }

    // Callers must pass TValue == T?, whose T is at most 8 bytes, so valueData0 holds all of it. Not inlined
    // and given only the fields it reads, so the inlined exact-type read before it keeps its code.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetWrapped<T, TValue>(Type? storedType, long valueData0, out TValue value) where T : struct
    {
        if (Unsafe.SizeOf<T>() > sizeof(long))
        {
            ThrowUnsupportedNullableCounterpart<T>();
        }

        if (storedType == typeof(T))
        {
            T? nullable = Unsafe.As<long, T>(ref valueData0);
            value = Unsafe.As<T?, TValue>(ref nullable);
            return true;
        }

        value = default!;
        return false;
    }

    // The second data field when a stored T? needs it, else a constant so a read of a smaller nullable
    // does not keep the field live.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long NullableValueData1<T>() where T : struct =>
        Unsafe.SizeOf<T?>() <= sizeof(long) ? 0 : _valueData1;

    // Callers must pass TValue == T, and valueData1 only when T? is larger than 8 bytes. Not inlined, as
    // TryGetWrapped.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetUnwrapped<T, TValue>(Type? storedType, long valueData0, long valueData1, out TValue value) where T : struct
    {
        if (Unsafe.SizeOf<T?>() > MaxSize)
        {
            ThrowUnsupportedNullableCounterpart<T>();
        }

        if (storedType == typeof(T?))
        {
            var storage = new InlineValueStorage();
            Unsafe.AsRef(in storage._valueData0) = valueData0;
            Unsafe.AsRef(in storage._valueData1) = valueData1;
            var nullable = Unsafe.ReadUnaligned<T?>(ref Unsafe.As<long, byte>(ref Unsafe.AsRef(in storage._valueData0)));
            if (nullable.HasValue)
            {
                var underlying = nullable.GetValueOrDefault();
                value = Unsafe.As<T, TValue>(ref underlying);
                return true;
            }
        }

        value = default!;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S1541", Justification = "The ordered primitive specializations keep common value boxing on a direct path before the cached delegate fallback.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S3776", Justification = "The ordered primitive specializations keep common value boxing on a direct path before the cached delegate fallback.")]
    public object? GetValueBoxed()
    {
        if (_storedType == null) return null;

        // Fast path for common primitive types (no reflection)
        ref var byteRef = ref Unsafe.As<long, byte>(ref Unsafe.AsRef(in _valueData0));

        // 1-8 byte types
        if (_storedType == typeof(int)) return Unsafe.ReadUnaligned<int>(ref byteRef);
        if (_storedType == typeof(long)) return Unsafe.ReadUnaligned<long>(ref byteRef);
        if (_storedType == typeof(double)) return Unsafe.ReadUnaligned<double>(ref byteRef);
        if (_storedType == typeof(float)) return Unsafe.ReadUnaligned<float>(ref byteRef);
        if (_storedType == typeof(bool)) return Unsafe.ReadUnaligned<bool>(ref byteRef);
        if (_storedType == typeof(byte)) return Unsafe.ReadUnaligned<byte>(ref byteRef);
        if (_storedType == typeof(short)) return Unsafe.ReadUnaligned<short>(ref byteRef);
        if (_storedType == typeof(uint)) return Unsafe.ReadUnaligned<uint>(ref byteRef);
        if (_storedType == typeof(ulong)) return Unsafe.ReadUnaligned<ulong>(ref byteRef);
        if (_storedType == typeof(ushort)) return Unsafe.ReadUnaligned<ushort>(ref byteRef);
        if (_storedType == typeof(sbyte)) return Unsafe.ReadUnaligned<sbyte>(ref byteRef);
        if (_storedType == typeof(char)) return Unsafe.ReadUnaligned<char>(ref byteRef);
        if (_storedType == typeof(DateTime)) return Unsafe.ReadUnaligned<DateTime>(ref byteRef);

        // 9-16 byte types
        if (_storedType == typeof(decimal)) return Unsafe.ReadUnaligned<decimal>(ref byteRef);
        if (_storedType == typeof(DateTimeOffset)) return Unsafe.ReadUnaligned<DateTimeOffset>(ref byteRef);
        if (_storedType == typeof(Guid)) return Unsafe.ReadUnaligned<Guid>(ref byteRef);
        if (_storedType == typeof(TimeSpan)) return Unsafe.ReadUnaligned<TimeSpan>(ref byteRef);

        // Custom structs: use cached delegate (first call creates delegate via reflection, subsequent calls are fast)
        return BoxingDelegates.GetOrAdd(_storedType, CreateBoxingDelegateForType)(this);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S3011", Justification = "Reflection accesses this type's known private factory to cache a typed boxing delegate; it does not inspect third-party internals or accept an external member name.")]
    private static Func<InlineValueStorage, object> CreateBoxingDelegateForType(Type type)
    {
        // Use reflection once to create a typed delegate, subsequent calls use the fast delegate
        var method = typeof(InlineValueStorage)
            .GetMethod(nameof(CreateBoxingDelegate), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type);

        return (Func<InlineValueStorage, object>)method.Invoke(null, null)!;
    }

    private static Func<InlineValueStorage, object> CreateBoxingDelegate<T>()
    {
        // This delegate is compiled once and reused - fast invocation after first call
        return static storage =>
        {
            storage.TryGetValue<T>(out var value);
            return value!;
        };
    }

    // Guards the nullable counterpart type lists: a larger type would read past the fields passed to the helper.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowUnsupportedNullableCounterpart<T>() =>
        throw new InvalidOperationException(
            $"InlineValueStorage cannot read '{typeof(T)}' as its nullable form or back: the type lists accept " +
            $"only types of at most {sizeof(long)} bytes whose nullable form fits {MaxSize} bytes.");

    // Kept out of Create so the (JIT-eliminated) guard does not bloat its inlined body.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowUnsupportedType<TValue>() =>
        throw new InvalidOperationException(
            $"InlineValueStorage cannot store '{typeof(TValue)}': it is a reference type, contains " +
            $"references (which the GC cannot track inside inline storage), or exceeds {MaxSize} bytes " +
            "(which would overwrite the adjacent type field). Route this type to BoxedValueHolder.");
}
