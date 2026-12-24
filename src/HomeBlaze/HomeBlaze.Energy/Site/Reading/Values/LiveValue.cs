namespace HomeBlaze.Energy.Site.Reading.Values;

/// <summary>
/// A value of a device as it is known now.
/// </summary>
internal sealed record LiveValue
{
    /// <summary>
    /// How long a device can be silent until its values count as missing.
    /// </summary>
    public static TimeSpan StaleTimeout { get; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// The value, or null when it is not known.
    /// </summary>
    public decimal? Value { get; init; }

    /// <summary>
    /// What the device has shown last, also when that is too old to count as the <see cref="Value"/>. Null when it shows nothing.
    /// </summary>
    public decimal? LastValue { get; init; }

    /// <summary>
    /// When the device last reported the value, whether it changed or not. Null without a value.
    /// </summary>
    public DateTimeOffset? ConfirmedAt { get; init; }

    /// <summary>
    /// When the device was last asked for the value, as far as it says so, otherwise when the value was written. Null without a value.
    /// </summary>
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>
    /// When the value last changed, by the clock of its device. Also set while the device reports no value, as far as it is known. Null for a calculated
    /// value.
    /// </summary>
    public DateTimeOffset? WrittenAt { get; init; }

    /// <summary>
    /// Why the value is not known, null for a known one.
    /// </summary>
    public MissingReason? MissingReason { get; init; }

    /// <summary>
    /// The reason for the user, as the end of a sentence that begins with the name of the value. Null for a known one. It stays the same as long as the
    /// reason does, so that it can be compared.
    /// </summary>
    public string? Problem { get; init; }

    /// <summary>
    /// Creates a value that is not known.
    /// </summary>
    public static LiveValue Missing(MissingReason reason, string problem) => new() { MissingReason = reason, Problem = problem };

    /// <summary>
    /// Gets how long a load can be silent, which is longer when a change at it is visible late.
    /// </summary>
    /// <param name="reportingDelay">The longest time after which a change is visible.</param>
    public static TimeSpan GetLoadTimeout(TimeSpan reportingDelay)
    {
        var timeout = reportingDelay + TimeSpan.FromMinutes(1);
        return timeout > StaleTimeout ? timeout : StaleTimeout;
    }
}
