using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Namotion.Interceptor.Tracking.Change.Performance;

/// <summary>
/// Inline storage for small value types (primitives, small structs) to avoid boxing. decimal?,
/// DateTimeOffset? and Guid? are stored as their underlying value, null as empty storage
/// (<see cref="StoredType"/> null).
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

    public Type? StoredType => _storedType;

    /// <summary>
    /// Whether <see cref="Create{TValue}"/> accepts <typeparamref name="TValue"/>. Folds to a JIT-time constant.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool CanStore<TValue>() =>
        IsWideNullable<TValue>() || FitsInline<TValue>();

    // The nullables Create stores unwrapped; Create and TryGetValue dispatch on each of them.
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
        // Nullables of 16-byte types exceed MaxSize only by their HasValue flag. They are stored as boxing
        // would: a non-null value as its underlying value, null as empty storage (StoredType null). The
        // (T?)(object?) casts fold away for a matching TValue; do not replace them with Unsafe.As on the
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
    private static InlineValueStorage CreateFromNullable<T>(T? value) where T : struct =>
        value.HasValue ? Create(value.GetValueOrDefault()) : default;

    // Reads a non-null value of T as T?; null (empty storage) is left to the caller's null handling.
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

    // Kept out of Create so the (JIT-eliminated) guard does not bloat its inlined body.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowUnsupportedType<TValue>() =>
        throw new InvalidOperationException(
            $"InlineValueStorage cannot store '{typeof(TValue)}': it is a reference type, contains " +
            $"references (which the GC cannot track inside inline storage), or exceeds {MaxSize} bytes " +
            "(which would overwrite the adjacent type field). Route this type to BoxedValueHolder.");
}
