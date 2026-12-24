using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading.Values;

namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// Decides whether a reading shows what the last command did, until when a load settles, and with which power it counts meanwhile.
/// </summary>
/// <remarks>
/// The grid meter shows a new power at once, and a load behind a cloud shows it up to a polling interval later. With the old reading, the surplus would change
/// by the difference in the wrong direction, and the power would swing.
/// </remarks>
internal static class LoadPowerRule
{
    // How long a device and its cloud can need until a reading shows what a command did.
    private static readonly TimeSpan CommandEffectDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether a reading was requested too early to show what the last command did, or is missing. False without a command.
    /// </summary>
    public static bool IsBeforeCommand(DateTimeOffset now, LiveValue reading, LoadCommand? lastCommand) =>
        // A command after now is from before the clock was set back.
        lastCommand is { SentAt: var sentAt } && sentAt <= now && !(reading.ReadAt >= sentAt + CommandEffectDelay);

    /// <summary>
    /// Gets when a load whose reading is <see cref="IsBeforeCommand"/> has settled at the latest, or null when that is over.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="lastCommand">The last command.</param>
    /// <param name="reportingDelay">The longest time after which a change of the power is visible.</param>
    public static DateTimeOffset? GetSettlingEnd(DateTimeOffset now, LoadCommand lastCommand, TimeSpan reportingDelay)
    {
        var end = lastCommand.SentAt + CommandEffectDelay + reportingDelay;
        return now < end ? end : null;
    }

    /// <summary>
    /// Gets the power in W that a load counts with while no reading shows what its last command did. Never more than it can draw: that would invent surplus,
    /// and the load itself or another one would then get it.
    /// </summary>
    /// <param name="reading">The last reading.</param>
    /// <param name="lastCommand">The last command, or null without one. With another setpoint than a power nothing is known, so it counts with nothing.</param>
    /// <param name="measuredDraw">What the allocation knows about a load that draws less than it gets, in W, otherwise null.</param>
    public static decimal GetLeastPower(LiveValue reading, LoadCommand? lastCommand, decimal? measuredDraw)
    {
        var setpoint = lastCommand is { Setpoint: { Kind: LoadSetpointKind.Power, Power: var power } } ? power : 0m;
        return Math.Min(Math.Min(setpoint, measuredDraw ?? setpoint), reading.Value ?? setpoint);
    }
}
