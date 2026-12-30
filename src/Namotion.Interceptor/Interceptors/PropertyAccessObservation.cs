using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Namotion.Interceptor.Interceptors;

/// <summary>
/// Observes every property read on the thread while it is installed, including reads of subjects
/// that have no context. Infrastructure for derived property tracking.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IPropertyReadObserver
{
    void OnPropertyRead(in PropertyReadObservation read);
}

/// <summary>
/// Observes every property write once it has passed the whole interceptor chain, including writes
/// of subjects that have no context. Must not throw when <see cref="PropertyWriteObservation.HasFailed"/>
/// is set, because the write's own exception is in flight. Infrastructure for derived property tracking.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IPropertyWriteObserver
{
    void OnPropertyWritten(in PropertyWriteObservation write);
}

/// <summary>
/// A property read as reported to the <see cref="IPropertyReadObserver"/>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct PropertyReadObservation
{
    public PropertyReadObservation(PropertyReference property)
    {
        Property = property;
    }

    /// <summary>The read property.</summary>
    public PropertyReference Property { get; }
}

/// <summary>
/// A property write as reported to the <see cref="IPropertyWriteObserver"/>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct PropertyWriteObservation
{
    public PropertyWriteObservation(
        PropertyReference property,
        bool isWritten,
        long rawTimestamp,
        bool isDerivedRecalculation,
        int depth,
        bool hasFailed,
        bool mayHaveMissedInterceptors)
    {
        Property = property;
        IsWritten = isWritten;
        RawTimestamp = rawTimestamp;
        IsDerivedRecalculation = isDerivedRecalculation;
        Depth = depth;
        HasFailed = hasFailed;
        MayHaveMissedInterceptors = mayHaveMissedInterceptors;
    }

    /// <summary>The written property.</summary>
    public PropertyReference Property { get; }

    /// <summary>Whether the value landed (false when an interceptor vetoed or captured it).</summary>
    public bool IsWritten { get; }

    /// <summary>
    /// The write's raw timestamp (ticks, negated for an explicit null scope), 0 when it did not land or the subject
    /// has no context.
    /// </summary>
    public long RawTimestamp { get; }

    /// <summary>Whether the write publishes a derived recalculation.</summary>
    public bool IsDerivedRecalculation { get; }

    /// <summary>The write's nesting depth on the thread, 1 for the outermost write.</summary>
    public int Depth { get; }

    /// <summary>Whether the chain threw.</summary>
    public bool HasFailed { get; }

    /// <summary>
    /// Whether the subject may have interceptors now that the write did not pass: its context changed while the write
    /// ran, or the write found none. False for a write that found none and whose type cannot hold a subject (a string
    /// or a value type without references).
    /// </summary>
    public bool MayHaveMissedInterceptors { get; }
}

/// <summary>
/// The read observer of the current thread, the write depth of the current thread, and the
/// process-wide write observer. Infrastructure for derived property tracking in
/// <c>Namotion.Interceptor.Tracking</c>, which installs both observers; not an extension point.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class PropertyAccessObservation
{
    [ThreadStatic]
    private static IPropertyReadObserver? _readObserver;

    [ThreadStatic]
    private static int _writeDepth;

    private static IPropertyWriteObserver? _writeObserver;

    private static bool _isWriteObserverInstalled;

    /// <summary>
    /// The read observer of the current thread. A single slot: whoever sets it replaces the previous observer, which
    /// sees no reads until it is set again. Derived property tracking sets it while a getter is recorded and restores
    /// the previous observer afterwards.
    /// </summary>
    public static IPropertyReadObserver? ReadObserver
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _readObserver;
        set => _readObserver = value;
    }

    public static int WriteDepth => _writeDepth;

    public static IPropertyWriteObserver? WriteObserver
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Volatile.Read(ref _writeObserver);
    }

    /// <summary>
    /// Installs the process-wide write observer. Installing the same observer again does nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">Another write observer is already installed.</exception>
    public static void SetWriteObserver(IPropertyWriteObserver observer)
    {
        var installed = Interlocked.CompareExchange(ref _writeObserver, observer, null);
        if (installed is not null && !ReferenceEquals(installed, observer))
        {
            throw new InvalidOperationException(
                $"The process-wide write observer is already installed ({installed.GetType().FullName}); " +
                $"{observer.GetType().FullName} cannot replace it.");
        }

        if (installed is null)
        {
            // Pairs with the read again of a write without a context, see "Observer installation" in
            // docs/design/tracking-derived-properties.md.
            try
            {
                Interlocked.MemoryBarrierProcessWide();
            }
            finally
            {
                Volatile.Write(ref _isWriteObserverInstalled, true);
            }

            return;
        }

        // A caller that lost the race returns only after the winner's barrier, like the winner.
        SpinWait.SpinUntil(static () => Volatile.Read(ref _isWriteObserverInstalled));
    }

    internal static int EnterWrite() => ++_writeDepth;

    internal static void ExitWrite(int depth) => _writeDepth = depth - 1;

    internal static void ReplaceWriteObserverForTests(IPropertyWriteObserver? observer)
    {
        Volatile.Write(ref _writeObserver, observer);
        Volatile.Write(ref _isWriteObserverInstalled, observer is not null);
    }
}
