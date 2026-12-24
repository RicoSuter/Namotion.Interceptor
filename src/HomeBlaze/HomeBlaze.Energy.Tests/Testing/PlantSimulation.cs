using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// Runs the calculation of the surplus and the allocation in a closed loop: the loads react to their setpoints, and the surplus follows from what the meters
/// then show.
/// </summary>
internal sealed class PlantSimulation(params PlantLoad[] loads)
{
    public const decimal HousePower = 400m;

    private const decimal BatteryCapacity = 10000m;
    private const decimal MaximumBatteryPower = 5000m;

    private readonly AllocationScenario _scenario = new([.. loads.Select(load => load.Input)]);
    private readonly List<PlantCycle> _cycles = [];

    /// <summary>How long after a change of its setpoint the power of a load is unknown.</summary>
    public TimeSpan ReadingDelay { get; init; }

    /// <summary>The circuits of the next cycle.</summary>
    public Func<ImmutableArray<CircuitInput>> GetCircuits { get; init; } = () => [];

    public SiteOptions Options { get; init; } = new() { ResidualPower = 0m };

    /// <summary>The level of the battery that balances the grid, or null without one.</summary>
    public decimal? BatteryLevel { get; set; }

    public IReadOnlyList<PlantCycle> Cycles => _cycles;

    private TimeSpan Time => _scenario.Now - AllocationScenario.StartTime;

    /// <summary>The cycles from the given time on.</summary>
    public IEnumerable<PlantCycle> After(double minutes) => _cycles.Where(cycle => cycle.Time >= TimeSpan.FromMinutes(minutes));

    /// <summary>The last cycle up to the given time.</summary>
    public PlantCycle At(double minutes) => _cycles.Last(cycle => cycle.Time <= TimeSpan.FromMinutes(minutes));

    public void Change(Func<LoadInput, LoadInput> change, string id) => _scenario.Change(change, id);

    /// <summary>Runs until the given time since the start, with a production that leaves the given surplus in W when no load runs.</summary>
    public void RunUntil(double minutes, decimal surplus)
    {
        while (Time < TimeSpan.FromMinutes(minutes))
        {
            _scenario.Advance(AllocationScenario.ControlInterval);
            RunCycle(surplus + HousePower);
        }
    }

    public string Describe() => string.Join('\n', _cycles);

    private void RunCycle(decimal production)
    {
        var powers = _scenario.Loads
            .Select((load, index) => load.State.Setpoint.Power is > 0 and var setpoint ? loads[index].GetDraw(setpoint, Time) : 0m)
            .ToArray();
        for (var index = 0; index < powers.Length; index++)
        {
            var load = _scenario.Loads[index];
            var isKnown = load.State.ChangedAt is not { } changedAt || _scenario.Now >= changedAt + ReadingDelay;
            decimal? power = isKnown ? powers[index] : null;
            _scenario.Change(input => input with { Power = power }, load.Id);
        }

        var inputs = _scenario.Loads;
        var reading = Balance(HousePower + powers.Sum() - production);
        var surplus = SurplusCalculator.Calculate(reading, Options, powers.Where((_, index) => inputs[index].FollowsSurplus).Sum());
        _scenario.Circuits = GetCircuits();
        _scenario.Run(surplus.Surplus, surplus.BatteryRule);
        _cycles.Add(new PlantCycle(Time, production, reading, surplus, powers, inputs, _scenario.Decisions));
    }

    private SiteReading Balance(decimal demand)
    {
        if (BatteryLevel is not { } level)
        {
            return new SiteReading(demand, null, null);
        }

        var power = Math.Clamp(demand, level < 1m ? -MaximumBatteryPower : 0m, level > 0m ? MaximumBatteryPower : 0m);
        BatteryLevel = Math.Clamp(level - power * (decimal)AllocationScenario.ControlInterval.TotalHours / BatteryCapacity, 0m, 1m);
        return new SiteReading(demand - power, power, level);
    }
}
