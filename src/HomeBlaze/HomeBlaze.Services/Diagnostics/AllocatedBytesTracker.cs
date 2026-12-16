namespace HomeBlaze.Services.Diagnostics;

// TODO: Remove with the .NET 11 upgrade, which fixes the count (dotnet/runtime#131069).
/// <summary>
/// Computes the bytes allocated between two readings of <see cref="GC.GetTotalAllocatedBytes(bool)"/> with
/// <c>precise</c> set, and skips the windows in which the count shows heaps leaving or returning. Not thread-safe.
/// </summary>
internal sealed class AllocatedBytesTracker
{
    // More than the heaps of any supported host; past it the oldest drop, usually one left by a partial return, is
    // forgotten.
    private const int MaximumDropCount = 64;

    // Drops not yet matched by a return, newest last: heaps leave from the highest number and return from the lowest
    // one out of service, so the heaps of the newest drop return first.
    private readonly long[] _drops = new long[MaximumDropCount];
    private int _dropCount;

    /// <summary>
    /// Returns the bytes allocated from <paramref name="previousTotal"/> to <paramref name="currentTotal"/>, or null
    /// when the total decreased or grew by at least the newest decrease not yet matched by such a growth.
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
        var allocatedBytes = currentTotal - previousTotal;
        var unmatchedBytes = allocatedBytes;
        var hasHeapsReturned = false;
        while (_dropCount > 0 && unmatchedBytes >= _drops[_dropCount - 1])
        {
            _dropCount--;
            unmatchedBytes -= _drops[_dropCount];
            hasHeapsReturned = true;
        }

        return hasHeapsReturned ? null : allocatedBytes;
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
