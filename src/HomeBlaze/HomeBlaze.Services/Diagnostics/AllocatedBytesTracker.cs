namespace HomeBlaze.Services.Diagnostics;

/// <summary>
/// Computes the bytes allocated between two readings of <see cref="GC.GetTotalAllocatedBytes(bool)"/> with
/// <c>precise</c> set, and detects the windows in which the server garbage collector changed its heap count.
/// </summary>
/// <remarks>
/// .NET 10 sums the count over the active heaps only (dotnet/runtime#118826, fixed in .NET 11). When the dynamic
/// heap count (DATAS, the default of the server garbage collector) takes heaps out of service, the count drops by
/// their totals, and it grows by the same totals when they return. Not thread-safe.
/// </remarks>
internal sealed class AllocatedBytesTracker
{
    // More than the heaps of any supported host; past it the oldest drop is forgotten.
    private const int MaximumDropCount = 64;

    // Drops not yet matched by a return, newest last: heaps leave from the highest number and return from the lowest
    // one out of service, so the heaps of the newest drop return first.
    private readonly long[] _drops = new long[MaximumDropCount];
    private int _dropCount;

    /// <summary>
    /// Returns the bytes allocated from <paramref name="previousTotal"/> to <paramref name="currentTotal"/>, or null
    /// when the heap count changed in between, so the difference does not tell the allocated bytes.
    /// </summary>
    public long? ComputeAllocatedBytes(long previousTotal, long currentTotal)
    {
        if (currentTotal < previousTotal)
        {
            // The precise count never decreases on its own, so heaps went out of service.
            PushDrop(previousTotal - currentTotal);
            return null;
        }

        // A drop is the totals of the heaps that left minus the bytes allocated in that window, so their return
        // grows the count by at least the drop.
        var difference = currentTotal - previousTotal;
        var hasHeapsReturned = false;
        while (_dropCount > 0 && difference >= _drops[_dropCount - 1])
        {
            _dropCount--;
            difference -= _drops[_dropCount];
            hasHeapsReturned = true;
        }

        return hasHeapsReturned ? null : currentTotal - previousTotal;
    }

    private void PushDrop(long drop)
    {
        if (_dropCount == MaximumDropCount)
        {
            Array.Copy(_drops, 1, _drops, 0, MaximumDropCount - 1);
            _dropCount--;
        }

        _drops[_dropCount++] = drop;
    }
}
