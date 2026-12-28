namespace Namotion.Interceptor.Testing;

/// <summary>
/// Measures the allocations of a test on its own thread.
/// </summary>
public static class AllocationTestHelpers
{
    private const int MaximumRounds = 3;

    /// <summary>
    /// Returns the bytes that a round of <paramref name="iterations"/> calls of <paramref name="body"/>
    /// allocates on the calling thread, which is the least of up to three rounds. The first round that
    /// allocates nothing is the last one.
    /// </summary>
    /// <remarks>
    /// Call the measured code once before, so that its caches are filled. Every round has to do the same
    /// work, because an allocation that happens in only one of them is not reported.
    /// </remarks>
    /// <param name="body">The code to measure. Runs up to three times <paramref name="iterations"/> times.</param>
    /// <param name="iterations">How often a round calls <paramref name="body"/>.</param>
    public static long MeasureAllocatedBytes(Action body, int iterations = 1)
    {
        // A background GC, which any test running in parallel can start, discards the unused rest of every
        // thread's allocation context (up to 8 KB) without taking it off the thread's counter, so a single
        // measurement can report bytes nobody allocated. While the body allocates nothing, the context stays
        // empty after that, so this happens in one round at most.
        var allocated = long.MaxValue;
        for (var round = 0; round < MaximumRounds && allocated > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var iteration = 0; iteration < iterations; iteration++)
            {
                body();
            }

            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return allocated;
    }
}
