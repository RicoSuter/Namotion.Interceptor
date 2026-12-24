namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// What the device of a load has reported last, whatever the last command was.
/// </summary>
/// <param name="Power">The power in W, or null when it is not known now.</param>
/// <param name="ReadAt">When the device was asked for it, null without a power.</param>
/// <param name="IsBeforeCommand">Whether it was read too early to show what the last command did, or is missing after a command.</param>
internal sealed record LoadMeasurement(decimal? Power, DateTimeOffset? ReadAt, bool IsBeforeCommand)
{
    /// <summary>
    /// The power in W that the device has shown last, however old that is, or null when it shows none.
    /// </summary>
    public decimal? LastPower { get; init; } = Power;
}
