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
    /// work, because an allocation that does not happen in every round is not reported. Lower
    /// <paramref name="iterations"/> only when the body repeats the measured code itself or must run
    /// exactly once per round: with one call per round, an allocation of every second call is missed.
    /// </remarks>
    /// <param name="body">The code to measure. Runs up to three times <paramref name="iterations"/> times.</param>
    /// <param name="iterations">How often a round calls <paramref name="body"/>.</param>
    public static long MeasureAllocatedBytes(Action body, int iterations = 100)
    {
        // A GC, which any test running in parallel can cause, adds bytes to a single measurement in two ways.
        // A background GC discards the unused rest of every thread's allocation context (up to 8 KB) without
        // taking it off the thread's counter, so the counter includes bytes nobody allocated. And any GC can
        // clear a cache that the runtime holds weakly, such as the names of an enum, which the next call
        // allocates again.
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
