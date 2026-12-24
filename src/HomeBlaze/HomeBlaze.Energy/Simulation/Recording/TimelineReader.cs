using System.Collections.Immutable;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Simulation.Recording.RealManager;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.Energy.Simulation.Recording.Vehicles;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// Reads the recorded values of a house from the history. It keeps the values of a range, so that a read that starts at the same time or
/// later only queries the new ones. A value that is recorded for an already read time is therefore only seen by another reader.
/// </summary>
/// <remarks>One read at a time, it is not thread-safe.</remarks>
/// <param name="stores">Gets the history stores, called once per read.</param>
internal sealed class TimelineReader(Func<IEnumerable<IHistoryStore>> stores)
{
    private readonly KnownStepValues _knownValues = new();

    // Those of the cars and of the control, apart from the others, because no step needs them to be covered.
    private readonly KnownStepValues _knownOptionalValues = new();
    private readonly VehicleReader _vehicleReader = new();

    /// <summary>
    /// Reads a time range in steps. Every step is the same in every range that contains it, so a long time can be read in pieces. A session
    /// is the same in every range that contains it completely, so the next piece starts at <see cref="HouseTimeline.ContinueFrom"/>.
    /// </summary>
    /// <remarks>
    /// The last steps need the recorded values until the longest <see cref="RecordedCharger.ReportingDelay"/> after
    /// <paramref name="to"/>. Read earlier, they can change when the charger reports.
    /// </remarks>
    /// <param name="sources">Where the values are in the history.</param>
    /// <param name="from">Start of the range, a multiple of <paramref name="step"/> since the Unix epoch.</param>
    /// <param name="to">End of the range, a multiple of <paramref name="step"/> since the Unix epoch and after <paramref name="from"/>.</param>
    /// <param name="step">The length of a step.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException">The range is empty or not made of whole steps.</exception>
    /// <exception cref="InvalidOperationException">The history returned only a part of the values.</exception>
    /// <exception cref="EnergyConfigurationException">
    /// The levels of a battery are known for at least an hour, and more than half of them are clearly not from 0 to 1.
    /// </exception>
    public async Task<HouseTimeline> ReadAsync(
        RecordedSources sources, DateTimeOffset from, DateTimeOffset to, TimeSpan step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ValidateRange(from, to, step);

        var delaySteps = sources.Chargers.Select(charger => SessionReader.GetDelaySteps(charger.ReportingDelay, step)).ToArray();
        var longestDelaySteps = delaySteps.DefaultIfEmpty().Max();

        // What a step needs from its neighbors: the base load that is held for it, and what decides the charging power of that step.
        var first = BaseLoadCalculator.GetMaximumHoldSteps(longestDelaySteps) + SessionReader.GetLateSteps(longestDelaySteps);
        if (!sources.Vehicles.IsEmpty)
        {
            // One more, because the first report of a car has to come after more than this time.
            first = Math.Max(first, (int)Math.Ceiling(PlugReports.LookBack / step) + 1);
        }

        var end = checked(first + (int)((to - from) / step));
        var start = from.ToUniversalTime() - first * step;

        _knownValues.StartRead(start, step, finalUntil: to.ToUniversalTime());
        _knownOptionalValues.StartRead(start, step, finalUntil: to.ToUniversalTime());
        IHistoryStore[] currentStores = [.. stores()];
        var series = new RecordedSeries(currentStores, start, step, end + longestDelaySteps, _knownValues);
        var optionalSeries = new RecordedSeries(currentStores, start, step, end + longestDelaySteps, _knownOptionalValues);
        var missingValues = new MissingValues(first, end);
        var gridPower = await series.ReadSumAsync(sources.Grid, missingValues, cancellationToken).ConfigureAwait(false);
        var production = await series.ReadSumAsync(sources.Production, missingValues, cancellationToken).ConfigureAwait(false);
        var (batteryPower, batteryLevel) = await ReadBatteriesAsync(sources, series, gridPower.Length, missingValues, cancellationToken)
            .ConfigureAwait(false);

        var chargers = new SessionReader[delaySteps.Length];
        for (var index = 0; index < chargers.Length; index++)
        {
            var charger = sources.Chargers[index];
            var (isPluggedIn, unknownCount) = await series.ReadLastKnownStateAsync(charger.IsPluggedInPath, cancellationToken).ConfigureAwait(false);
            var power = await series.ReadAverageAsync(charger.ChargingPowerPath, cancellationToken).ConfigureAwait(false);
            chargers[index] = new SessionReader(charger.Id, start, step, isPluggedIn, power, delaySteps[index])
            {
                Phases = charger.PhasesPath is { } path
                    ? await optionalSeries.ReadLastAsync(path, cancellationToken).ConfigureAwait(false)
                    : null
            };
            missingValues.AddUntil(charger.IsPluggedInPath, unknownCount);
            missingValues.Add(charger.ChargingPowerPath, chargers[index].ReportedPower);
        }

        var values = CalculateValues(sources, gridPower, production, batteryPower, batteryLevel, chargers);
        var control = await new ControlReader(optionalSeries, end + longestDelaySteps).ReadAsync(sources, cancellationToken).ConfigureAwait(false);
        var sessions = await _vehicleReader.ReadAsync(
            optionalSeries,
            sources.Vehicles,
            [.. chargers.SelectMany((charger, index) => charger
                .Read(first, end, values.IsCovered, control is null ? null : control.Loads[index].IsHeldBack)
                .Select(session => (session, charger, sources.Chargers[index].ReportingDelay)))],
            to.ToUniversalTime(),
            cancellationToken).ConfigureAwait(false);

        values = values.Slice(first..end);
        ImmutableArray<string> chargerIds = [.. sources.Chargers.Select(charger => charger.Id)];
        return new HouseTimeline(from.ToUniversalTime(), step, chargerIds, values, [.. sessions.OrderBy(session => session.PluggedInAt)])
        {
            MissingValues = missingValues,
            Control = control?.Slice(first..end)
        };
    }

    /// <summary>
    /// Gets how much of a time that was read the stores had recorded at that moment, for the value with the least. Whole steps only. A store that
    /// is down for a moment leaves a gap in some values and has their time again afterwards.
    /// </summary>
    /// <param name="from">Start of the time.</param>
    /// <param name="to">End of the time, at most the one of the last read.</param>
    public TimeSpan GetRecordedTime(DateTimeOffset from, DateTimeOffset to) => _knownValues.GetRecordedTime(from, to);

    // The level of several batteries is weighted by their capacity.
    private static async Task<(double[] Power, double[] Level)> ReadBatteriesAsync(
        RecordedSources sources, RecordedSeries series, int count, MissingValues missingValues, CancellationToken cancellationToken)
    {
        var power = new double[count];
        var level = new double[count];
        var capacity = sources.Batteries.Sum(battery => battery.Capacity);
        foreach (var battery in sources.Batteries)
        {
            var values = await new BatteryReader(series, battery).ReadAsync(cancellationToken).ConfigureAwait(false);
            missingValues.Add(battery.PowerPath, values.Power);
            missingValues.Add(battery.LevelPath, values.Level);
            var weight = (double)(battery.Capacity / capacity);
            for (var index = 0; index < count; index++)
            {
                power[index] += values.Power[index];
                level[index] += weight * values.Level[index];
            }
        }

        return (power, level);
    }

    private static TimelineValues CalculateValues(
        RecordedSources sources, double[] gridPower, double[] production, double[] batteryPower, double[] batteryLevel, SessionReader[] chargers)
    {
        var pvPower = new double[production.Length];
        var consumption = new double[production.Length];
        for (var index = 0; index < production.Length; index++)
        {
            // Every value is part of the sum also where it cancels out, so that a missing one makes the step uncovered.
            var includedPower = sources.ProductionIncludesBattery ? batteryPower[index] : 0d;
            pvPower[index] = production[index] - includedPower;

            // An inverter without sun draws power, which is consumption like any other.
            var inverterConsumption = Math.Max(0d, -pvPower[index]);
            consumption[index] = double.IsNaN(batteryLevel[index])
                ? double.NaN
                : gridPower[index] + production[index] + (batteryPower[index] - includedPower) + inverterConsumption;
        }

        return new TimelineValues(
            gridPower,
            pvPower,
            batteryPower,
            batteryLevel,
            BaseLoadCalculator.Calculate(consumption, chargers),
            [.. chargers.Select(charger => charger.ChargingPower)]);
    }

    private static void ValidateRange(DateTimeOffset from, DateTimeOffset to, TimeSpan step)
    {
        if (step <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "The step must be above 0.");
        }

        if (from >= to)
        {
            throw new ArgumentException("The start must be before the end.", nameof(from));
        }

        // The buckets of the history are anchored at the Unix epoch, so other ranges would begin or end within one.
        if (BucketAlignment.BucketStart(from, step) != from)
        {
            throw new ArgumentException($"The start {from:O} is not a multiple of the step.", nameof(from));
        }

        if (BucketAlignment.BucketStart(to, step) != to)
        {
            throw new ArgumentException($"The end {to:O} is not a multiple of the step.", nameof(to));
        }
    }
}
