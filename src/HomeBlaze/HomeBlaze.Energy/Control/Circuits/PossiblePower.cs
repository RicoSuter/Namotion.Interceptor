using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;

namespace HomeBlaze.Energy.Control.Circuits;

/// <summary>
/// Follows the most that a device can draw. A lower setpoint only counts when a reading after it has shown it, because the command can be late or lost.
/// </summary>
/// <param name="value">The most in W that the device could draw when it was last known.</param>
internal sealed class PossiblePower(decimal value)
{
    // Cars draw some percent more than their setpoint, which is no reason to reduce another one.
    private const decimal Tolerance = 1.05m;
    private const decimal IdlePower = 100m;

    private bool _isSaved = true;

    /// <summary>
    /// The most in W that the device can draw.
    /// </summary>
    public decimal Value { get; private set; } = value;

    /// <summary>
    /// What the device can draw in W more than the allocation has counted: what it draws more than its last setpoint although a reading after it was made, or
    /// everything while the allocation does not plan with it.
    /// </summary>
    public decimal Excess { get; private set; }

    /// <summary>
    /// Takes the next reading.
    /// </summary>
    /// <param name="measurement">The reading.</param>
    /// <param name="lastSetpoint">The last setpoint that was sent, or null when the device still runs by itself.</param>
    /// <param name="bookedPower">What the last allocation has counted for the load in W.</param>
    /// <param name="maximumPower">The most in W that the device draws by itself.</param>
    public void Follow(LoadMeasurement measurement, LoadSetpoint? lastSetpoint, decimal bookedPower, decimal maximumPower)
    {
        var allowed = lastSetpoint switch
        {
            { Kind: LoadSetpointKind.Off } => 0m,
            { Kind: LoadSetpointKind.Power, Power: var power } => power,
            _ => maximumPower
        };

        var drawn = GetDrawnPower(measurement.Power, allowed);
        _isSaved = false;
        Value = measurement.IsBeforeCommand ? Math.Max(Value, Math.Max(allowed, drawn)) : Math.Max(allowed, drawn);
        Excess = measurement.IsBeforeCommand ? 0m : Math.Max(0m, GetDrawnPower(measurement.Power, bookedPower) - bookedPower);
    }

    /// <summary>
    /// Takes the next reading of a device that the allocation does not plan with, such as one that cannot be reached. It takes its power from the circuit all
    /// the same: what a reading shows or, without one, the most that was last known.
    /// </summary>
    /// <param name="measurement">The reading.</param>
    /// <param name="arrivedPower">The power in W that the last command allows when it has arrived, otherwise 0.</param>
    public void FollowUnplanned(LoadMeasurement measurement, decimal arrivedPower)
    {
        if (_isSaved && measurement.Power is not null)
        {
            // Only a reading is newer. A device without a connection can show 0 W although it draws power.
            Value = 0m;
        }

        var drawn = measurement.LastPower is > IdlePower and var power ? power : 0m;
        if (measurement.Power is null || measurement.IsBeforeCommand)
        {
            // Without any reading, the command has already counted before.
            drawn = Math.Max(Math.Max(Value, drawn), measurement.ReadAt is null ? 0m : arrivedPower);
        }

        (Value, Excess, _isSaved) = (drawn, drawn, false);
    }

    /// <summary>
    /// Starts again for a device that cannot draw anything, such as a charger without a car.
    /// </summary>
    public void Clear() => (Value, Excess, _isSaved) = (0m, 0m, false);

    private static decimal GetDrawnPower(decimal? power, decimal allowed) =>
        power is { } drawn && drawn > allowed * Tolerance + IdlePower ? drawn : Math.Min(power ?? 0m, allowed);
}
