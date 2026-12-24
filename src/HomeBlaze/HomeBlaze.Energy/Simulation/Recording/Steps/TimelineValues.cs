using System.Collections.Immutable;

namespace HomeBlaze.Energy.Simulation.Recording.Steps;

/// <summary>
/// The values of consecutive steps, one array per quantity because a year has about a million steps.
/// </summary>
/// <param name="GridPower">Power in W from the grid, positive when importing.</param>
/// <param name="PvPower">Power in W of the PV.</param>
/// <param name="BatteryPower">Power in W from the batteries, positive when discharging.</param>
/// <param name="BatteryLevel">Level from 0 to 1 of the batteries.</param>
/// <param name="BaseLoad">Power in W of the base load, NaN in a step for which any value is missing.</param>
/// <param name="ChargingPower">Power in W per charger that belongs to a session.</param>
internal sealed record TimelineValues(
    double[] GridPower,
    double[] PvPower,
    double[] BatteryPower,
    double[] BatteryLevel,
    double[] BaseLoad,
    ImmutableArray<double[]> ChargingPower)
{
    public bool IsCovered(int index) => !double.IsNaN(BaseLoad[index]);

    public TimelineValues Slice(Range range) => new(
        GridPower[range],
        PvPower[range],
        BatteryPower[range],
        BatteryLevel[range],
        BaseLoad[range],
        [.. ChargingPower.Select(power => power[range])]);

    /// <summary>
    /// The powers in W by which the PV power and the base load of a covered step are below 0, which are raised to 0 in a <see cref="HouseTimeline"/>.
    /// </summary>
    public (decimal PvPower, decimal BaseLoad) GetNegativePower(int index) =>
        ((decimal)Math.Max(0d, -PvPower[index]), (decimal)Math.Max(0d, -BaseLoad[index]));
}
