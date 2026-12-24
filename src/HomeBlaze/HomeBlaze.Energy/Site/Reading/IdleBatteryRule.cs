namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// Decides whether a battery that reports no power is idle, as many batteries do. It is as long as its level is known and has stayed where it was when the
/// power was last known. It follows one battery.
/// </summary>
internal sealed class IdleBatteryRule
{
    private const decimal MaximumIdleLevelChange = 0.01m;

    // A battery can report slightly more than full or less than empty, for example while it calibrates.
    private const double MaximumLevelError = 0.05d;

    // The level when the power was last known. NaN when it was unknown or has changed since, until the power is known again.
    private double _idleLevel = double.NaN;

    /// <summary>
    /// Whether the battery can be idle before its power is known again.
    /// </summary>
    public bool CanBeIdle => !double.IsNaN(_idleLevel);

    /// <summary>
    /// Whether a number is a level from 0 to 1, or so close that the battery can have reported it by its own inaccuracy.
    /// </summary>
    public static bool IsLevel(double level) => level is >= -MaximumLevelError and <= 1d + MaximumLevelError;

    /// <summary>
    /// Takes the next values.
    /// </summary>
    /// <param name="isPowerKnown">Whether the battery reports a power.</param>
    /// <param name="level">The level, or <see cref="double.NaN"/> when it is unknown.</param>
    /// <returns>Whether a battery that reports no power counts as idle. False for one that reports it.</returns>
    public bool Follow(bool isPowerKnown, double level)
    {
        if (isPowerKnown)
        {
            _idleLevel = level;
            return false;
        }

        if (double.IsNaN(level) || double.IsNaN(_idleLevel))
        {
            return false;
        }

        // As decimals, because 0.51 - 0.50 is above 0.01 as double.
        if (Math.Abs((decimal)level - (decimal)_idleLevel) > MaximumIdleLevelChange)
        {
            _idleLevel = double.NaN;
            return false;
        }

        return true;
    }
}
