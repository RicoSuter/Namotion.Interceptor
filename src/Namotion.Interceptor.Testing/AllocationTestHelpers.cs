namespace Namotion.Interceptor.Testing;

/// <summary>
/// Helper methods for tests which assert how much memory an operation allocates.
/// </summary>
public static class AllocationTestHelpers
{
    private const int MaximumRounds = 3;

    /// <summary>
    /// Runs the action in up to three rounds and returns the fewest bytes one of them allocated on the current thread.
    /// Warm the action up first, as an allocation of the first round only is not reported.
    /// </summary>
    /// <param name="action">The action to measure.</param>
    /// <param name="prepare">Brings the action back into the state to measure before every round. It is not measured.</param>
    public static long MeasureAllocatedBytes(Action action, Action? prepare = null)
    {
        // A background GC, such as one that a parallel test causes, discards the rest of the allocation buffer of every
        // thread, and the runtime counts that rest as allocated. A single round can therefore report up to 8 KB for an
        // action that allocates nothing, while an allocation of the action itself is in every round.
        var fewestBytes = long.MaxValue;
        for (var round = 0; round < MaximumRounds && fewestBytes > 0; round++)
        {
            prepare?.Invoke();

            var before = GC.GetAllocatedBytesForCurrentThread();
            action();
            fewestBytes = Math.Min(fewestBytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return fewestBytes;
    }
}
