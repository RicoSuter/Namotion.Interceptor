namespace Namotion.Interceptor.OpcUa.Client.Resilience;

/// <summary>
/// Spaces the retries of a failure that is expected to last, counted in health checks: after a failed attempt the
/// next check retries, then the gap doubles to 2, 4, 8 and so on checks, capped. Not thread-safe.
/// </summary>
internal sealed class HealthCheckBackoff
{
    private static readonly TimeSpan MaxRetryGap = TimeSpan.FromMinutes(5);

    private readonly int _maxGapChecks;

    // The checks from the last attempt to the next one, 0 before the first failed attempt.
    private int _gap;
    private int _checksToSkip;

    /// <param name="maxGapChecks">The largest gap in checks, see <see cref="GetMaxGapChecks"/>.</param>
    public HealthCheckBackoff(int maxGapChecks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGapChecks, 1);
        _maxGapChecks = maxGapChecks;
    }

    /// <summary>
    /// Gets the most checks of <paramref name="checkInterval"/> that fit into five minutes, and at least one.
    /// </summary>
    public static int GetMaxGapChecks(TimeSpan checkInterval) => Math.Max(1, (int)(MaxRetryGap / checkInterval));

    /// <summary>
    /// Returns true if the current check falls into the gap and must not attempt, and counts that check.
    /// </summary>
    public bool ShouldSkip()
    {
        if (_checksToSkip > 0)
        {
            _checksToSkip--;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Records a failed attempt, which doubles the gap before the next one.
    /// </summary>
    public void RecordFailure()
    {
        _gap = Math.Clamp(_gap * 2, 1, _maxGapChecks);
        _checksToSkip = _gap - 1;
    }

    /// <summary>
    /// Starts over, so the next check attempts.
    /// </summary>
    public void Reset()
    {
        _gap = 0;
        _checksToSkip = 0;
    }
}
