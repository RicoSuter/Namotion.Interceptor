using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// One cycle of a <see cref="PlantSimulation"/>: what the loads drew before it and the readings that they caused, and what was decided from them.
/// </summary>
internal sealed record PlantCycle(
    TimeSpan Time, decimal Production, SiteReading Reading, SurplusResult Surplus, decimal[] Powers, ImmutableArray<LoadInput> Loads, ImmutableArray<LoadDecision> Decisions)
{
    /// <summary>The setpoints in W, 0 for off.</summary>
    public decimal[] Setpoints { get; } = [.. Decisions.Select(decision => decision.Setpoint.Power)];

    /// <summary>What the loads that follow the surplus take from it in W according to the plan.</summary>
    public decimal PlannedPower => Loads.Zip(Decisions)
        .Where(pair => pair.First.FollowsSurplus)
        .Sum(pair => Math.Min(pair.Second.Setpoint.Power, pair.Second.State.MeasuredDraw ?? decimal.MaxValue));

    public override string ToString()
    {
        var loads = Decisions.Select((decision, index) => $"{decision.Id} drew {Powers[index],5:0}, gets {decision.Setpoint.Power,5:0} {decision.Reason.Kind}");
        return $"{Time:hh\\:mm\\:ss}, battery {Reading.BatteryLevel:0.00}, grid {Reading.GridPower,6:0} W, {Surplus.Surplus,6:0} W: {string.Join(" | ", loads)}";
    }
}
