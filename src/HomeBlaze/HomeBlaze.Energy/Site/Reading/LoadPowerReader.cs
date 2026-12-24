using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading.Values;

namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// Reads the power of loads, and decides whether they have settled after their last command.
/// </summary>
/// <remarks>One read at a time, it is not thread-safe.</remarks>
/// <param name="values">Reads the values of the devices.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class LoadPowerReader(LiveValueReader values, TimeProvider timeProvider)
{
    // When the power of each load was last known.
    private readonly Dictionary<string, long> _knownAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LoadMeasurement> _measurements = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandEffect> _effects = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets what the last <see cref="Read"/> of a load has found.
    /// </summary>
    public LoadMeasurement GetMeasurement(string name) => _measurements[name];

    /// <summary>
    /// Reads the power of a load. Read every load in every cycle, also one that is not ready.
    /// </summary>
    /// <param name="name">The name of the load in <see cref="EnergyManager.Loads"/>.</param>
    /// <param name="load">The load.</param>
    /// <param name="lastCommand">The last command that was sent to it, or null without one.</param>
    /// <param name="measuredDraw">The <see cref="Allocation.Inputs.LoadState.MeasuredDraw"/> of its last decision.</param>
    public LoadPowerReading Read(string name, FlexibleLoadAdapter load, LoadCommand? lastCommand, decimal? measuredDraw)
    {
        var source = load.FindPower();
        var timeout = LiveValue.GetLoadTimeout(source.ReportingDelay);
        var reading = ReadValue(source, timeout);

        // Without power there is none to wait for, whatever the command asked for.
        var now = timeProvider.GetUtcNow();
        var isOld = IsBeforeCommand(name, now, reading, lastCommand, source.ReportingDelay);
        // Without the former power, because a cable is better protected too early than too late.
        _measurements[name] = new LoadMeasurement(reading.Value, reading.ReadAt, LoadPowerRule.IsBeforeCommand(now, reading, lastCommand)) { LastPower = reading.LastValue };
        var isWaiting = source.IsWaitingForPower && reading.Value is not null;
        var isBeforeCommand = !isWaiting && isOld;
        var power = isBeforeCommand ? null : reading.Value;
        var missing = IsMissingForLong(name, reading, timeout) ? new MissingInput($"Load '{name}'", source.Path, reading.Problem!) : null;
        return new LoadPowerReading(
            isWaiting ? null : power,
            power ?? LoadPowerRule.GetLeastPower(reading, lastCommand, measuredDraw),
            isWaiting || isBeforeCommand ? null : reading.ReadAt,
            isBeforeCommand ? LoadPowerRule.GetSettlingEnd(now, lastCommand!, source.ReportingDelay) : null,
            missing)
        {
            RunsOnSurplus = RunsOnSurplus(load, lastCommand)
        };
    }

    private bool IsBeforeCommand(string name, DateTimeOffset now, LiveValue reading, LoadCommand? lastCommand, TimeSpan reportingDelay)
    {
        if (!_effects.TryGetValue(name, out var effect))
        {
            _effects[name] = effect = new CommandEffect();
        }

        // After the reporting delay, the device just does not do what it was asked for.
        var showsFormerPower = effect.ShowsFormerPower(lastCommand, reading.Value)
            && lastCommand?.SentAt <= now && LoadPowerRule.GetSettlingEnd(now, lastCommand, reportingDelay) is not null;
        return showsFormerPower || LoadPowerRule.IsBeforeCommand(now, reading, lastCommand);
    }

    private static bool RunsOnSurplus(FlexibleLoadAdapter load, LoadCommand? lastCommand) =>
        load.Mode == FlexibleLoadMode.Optimize && lastCommand is { Setpoint.Kind: LoadSetpointKind.Power };

    private LiveValue ReadValue(LoadPowerSource source, TimeSpan timeout) => source.Property is { } property
        ? values.Read(source.Path, property, StateUnit.Watt, timeout)
        : LiveValue.Missing(MissingReason.NotFound, source.Problem!);

    private bool IsMissingForLong(string name, LiveValue reading, TimeSpan timeout)
    {
        if (reading.Value is not null)
        {
            _knownAt[name] = timeProvider.GetTimestamp();
            return false;
        }

        return reading.MissingReason == MissingReason.Outdated
            || !_knownAt.TryGetValue(name, out var knownAt)
            || timeProvider.GetElapsedTime(knownAt) > timeout;
    }
}
