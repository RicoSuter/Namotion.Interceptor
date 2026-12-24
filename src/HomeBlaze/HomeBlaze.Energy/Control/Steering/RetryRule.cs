namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// Decides when a device may get the next call: never twice within an interval, and ever later while calls fail or have no effect.
/// </summary>
/// <param name="timeProvider">The clock. Setting the time does not matter.</param>
internal sealed class RetryRule(TimeProvider timeProvider)
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaximumInterval = TimeSpan.FromMinutes(30);

    // A car without power must not wait longer than this after its charger can be reached again.
    private static readonly TimeSpan MaximumGiveBackInterval = TimeSpan.FromMinutes(10);

    private long? _lastSentAt;
    private int _repetitions;

    /// <summary>
    /// How many calls have failed in a row.
    /// </summary>
    public int Failures { get; private set; }

    /// <summary>
    /// How long ago the last command was sent, or null when none is known.
    /// </summary>
    public TimeSpan? SinceLastSent => _lastSentAt is { } sentAt ? timeProvider.GetElapsedTime(sentAt) : null;

    /// <summary>
    /// Takes over a command that was sent before a restart.
    /// </summary>
    public void Restore(DateTimeOffset sentAt)
    {
        // One in the future is from before the clock was set back.
        var elapsed = timeProvider.GetUtcNow() - sentAt;
        _lastSentAt = timeProvider.GetTimestamp() - (elapsed > TimeSpan.Zero ? (long)(elapsed.TotalSeconds * timeProvider.TimestampFrequency) : 0);
    }

    /// <summary>
    /// Takes the result of a call.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="isRepeated">Whether the command before had the same setpoint.</param>
    public void Add(LoadCallResult result, bool isRepeated)
    {
        Failures = result.Error is null ? 0 : Failures + 1;
        if (result.WasSent)
        {
            // One that was needed a long time after the last one has another cause.
            _repetitions = isRepeated && SinceLastSent < MaximumInterval ? _repetitions + 1 : 0;
            _lastSentAt = timeProvider.GetTimestamp();
        }
    }

    /// <summary>
    /// Forgets the failures, for example when the device can be reached again or when something else is asked of it.
    /// </summary>
    public void Reset()
    {
        Failures = 0;
        _repetitions = 0;
    }

    /// <summary>
    /// Whether a call for another setpoint than the last one may be made.
    /// </summary>
    public bool AllowsChange(TimeSpan changeInterval) => !(SinceLastSent < GetInterval(changeInterval));

    /// <summary>
    /// Whether a call may be made that can send the last setpoint again.
    /// </summary>
    public bool AllowsRepetition(TimeSpan changeInterval, bool isGivingBack)
    {
        var maximum = isGivingBack ? MaximumGiveBackInterval : MaximumInterval;
        var wait = GetInterval(changeInterval) * Math.Pow(2, Math.Min(Math.Max(Failures - 1, _repetitions), 10));
        return !(SinceLastSent < (wait < maximum ? wait : maximum));
    }

    private static TimeSpan GetInterval(TimeSpan changeInterval) => changeInterval > MinimumInterval ? changeInterval : MinimumInterval;
}
