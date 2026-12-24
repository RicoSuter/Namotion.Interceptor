using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// Runs the allocation over time and carries the state of every load from cycle to cycle.
/// </summary>
internal sealed class AllocationScenario
{
    public const string DefaultId = "Charger";

    public static readonly TimeSpan ControlInterval = TimeSpan.FromSeconds(30);

    public static readonly ContinuousPowerModel ThreePhaseModel = new(4140m, 11040m, 690m, 3);

    public static readonly ContinuousPowerModel OnePhaseModel = new(1380m, 3680m, 230m, 1);

    /// <summary>The time of a new scenario.</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _timeProvider = new(StartTime);
    private ImmutableArray<LoadInput> _loads;
    private ImmutableArray<LoadDecision> _decisions = [];

    public AllocationScenario(params LoadInput[] loads)
    {
        _loads = loads.Length > 0 ? [.. loads] : [CreateLoad()];
    }

    public DateTimeOffset Now => _timeProvider.GetUtcNow();

    /// <summary>The circuits for the next cycle.</summary>
    public ImmutableArray<CircuitInput> Circuits { get; set; } = [];

    /// <summary>The loads with the state for the next cycle.</summary>
    public ImmutableArray<LoadInput> Loads => _loads;

    /// <summary>The decision of the last cycle, for a scenario with a single load.</summary>
    public LoadDecision Decision => _decisions.Single();

    /// <summary>The decisions of the last cycle, in the order of the loads.</summary>
    public ImmutableArray<LoadDecision> Decisions => _decisions;

    public LoadDecision this[string id] => _decisions.Single(decision => decision.Id == id);

    /// <summary>A ready three-phase charger in mode Optimize without grid permission.</summary>
    public static LoadInput CreateLoad(string id = DefaultId) => new(
        id,
        FlexibleLoadMode.Optimize,
        Priority: 1,
        ThreePhaseModel,
        IsReady: true,
        FillLevel: null,
        Power: null,
        RequestsFastPower: false,
        new LoadOptions { ChangeThreshold = 690m },
        Allowance: 0m,
        Circuit: null,
        new LoadState());

    /// <summary>A load like <see cref="CreateLoad"/> that runs for an hour and got its power the given time before <see cref="StartTime"/>.</summary>
    public static LoadInput CreateRunningLoad(string id, decimal power, TimeSpan changedBefore) => CreateLoad(id) with
    {
        State = new LoadState
        {
            Setpoint = LoadSetpoint.OfPower(power),
            ReadySince = StartTime - TimeSpan.FromHours(1),
            SwitchedAt = StartTime - TimeSpan.FromHours(1),
            ChangedAt = StartTime - changedBefore
        }
    };

    public void Advance(TimeSpan duration) => _timeProvider.Advance(duration);

    public void SetClockBack(TimeSpan duration) => _timeProvider.AdjustTime(Now - duration);

    public void Change(Func<LoadInput, LoadInput> change, string id = DefaultId) =>
        _loads = [.. _loads.Select(load => load.Id == id ? change(load) : load)];

    /// <summary>Runs one cycle at the current time.</summary>
    public void Run(decimal surplus, BatteryRule rule = BatteryRule.NoBattery)
    {
        _decisions = Allocator.Allocate(Now, new SurplusResult(surplus, rule), _loads, Circuits);
        _loads = [.. _loads.Zip(_decisions, (load, decision) => load with { State = decision.State })];
    }

    /// <summary>Runs a cycle after every control interval until the duration has passed, the last one at its end.</summary>
    public void RunFor(TimeSpan duration, decimal surplus, BatteryRule rule = BatteryRule.NoBattery)
    {
        for (var elapsed = ControlInterval; elapsed <= duration; elapsed += ControlInterval)
        {
            Advance(ControlInterval);
            Run(surplus, rule);
        }
    }

    /// <summary>Starts the load on 5000 W and lets it run for the duration.</summary>
    public void StartAndRunFor(TimeSpan duration)
    {
        Run(5000m);
        RunFor(TimeSpan.FromMinutes(5) + duration, 5000m);
    }
}
