using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// Remembers what a load drew before its last command, because a cloud can still show that long after the command.
/// </summary>
internal sealed class CommandEffect
{
    // A car draws some percent more or less than its setpoint, and its power is never quite steady.
    private const decimal RelativeTolerance = 0.05m;
    private const decimal Tolerance = 100m;

    private LoadCommand? _command;
    private decimal? _powerBefore;
    private decimal? _askedBefore;
    private decimal? _lastPower;

    /// <summary>
    /// Takes the next reading.
    /// </summary>
    /// <param name="command">The last command, or null without one.</param>
    /// <param name="power">The power in W that the device has reported last, or null when it is not known.</param>
    /// <returns>
    /// Whether the reading still shows the power from before the command, and not the one that was asked for. That is also what the command before it had
    /// asked for, because no reading may have shown that yet.
    /// </returns>
    public bool ShowsFormerPower(LoadCommand? command, decimal? power)
    {
        if (command != _command)
        {
            // The same setpoint comes again and again while its call runs.
            _askedBefore = command?.Setpoint == _command?.Setpoint ? _askedBefore : GetAskedPower(_command);
            (_command, _powerBefore) = (command, _lastPower);
        }

        _lastPower = power ?? _lastPower;
        return GetAskedPower(command) is { } asked && !IsSame(power, asked) && (IsSame(power, _powerBefore) || IsSame(power, _askedBefore));
    }

    private static decimal? GetAskedPower(LoadCommand? command) => command is { Setpoint: { Kind: not LoadSetpointKind.Normal, Power: var asked } } ? asked : null;

    private static bool IsSame(decimal? first, decimal? second) =>
        first is { } one && second is { } other && Math.Abs(one - other) <= Math.Max(one, other) * RelativeTolerance + Tolerance;
}
