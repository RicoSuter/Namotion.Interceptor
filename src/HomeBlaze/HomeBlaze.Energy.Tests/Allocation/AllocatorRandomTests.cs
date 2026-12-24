using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

/// <summary>
/// Checks rules that hold for every combination of loads, on random sites with a fixed seed.
/// </summary>
public class AllocatorRandomTests
{
    private const int ScenarioCount = 150;
    private const int CycleCount = 100;

    private static readonly ImmutableArray<LoadPowerModel> Models =
    [
        AllocationScenario.ThreePhaseModel,
        new ContinuousPowerModel(1380m, 3680m, 230m, 1),
        new ContinuousPowerModel(4140m, 11000m, 690m, 3),
        new ContinuousPowerModel(3220m, 6220m, 3000m / 13m, 3),
        new ContinuousPowerModel(1000m, 3500m, 1000m, 3),
        new ContinuousPowerModel(2000m, 2000m, 1m, 1)
    ];

    private static readonly ImmutableArray<FlexibleLoadMode> Modes =
    [
        FlexibleLoadMode.Optimize, FlexibleLoadMode.Optimize, FlexibleLoadMode.Optimize, FlexibleLoadMode.Optimize,
        FlexibleLoadMode.Optimize, FlexibleLoadMode.Off, FlexibleLoadMode.Normal, FlexibleLoadMode.Fast
    ];

    private static readonly ImmutableArray<BatteryRule> BatteryRules =
        [BatteryRule.NoBattery, BatteryRule.NoBattery, BatteryRule.SharesWithLoads, BatteryRule.KeepsLoadsRunning, BatteryRule.StartsLoads];

    private int _cyclesWithoutHeldPower;
    private int _cyclesWithoutHeldLoad;
    private int _cyclesWithLoadsThatDrawLess;
    private int _cyclesWithLoadsLimitedByCircuits;

    [Fact]
    public void WhenLoadsAndSurplusAreRandom_ThenEveryCycleKeepsTheRules()
    {
        // Arrange
        var random = new Random(20260601);

        // Act & Assert
        for (var index = 0; index < ScenarioCount; index++)
        {
            RunRandomScenario(random, index);
        }

        // The rules must have been checked often enough without held loads, and with loads that draw less than they get.
        Assert.InRange(_cyclesWithoutHeldPower, 1000, ScenarioCount * CycleCount);
        Assert.InRange(_cyclesWithoutHeldLoad, 1000, ScenarioCount * CycleCount);
        Assert.InRange(_cyclesWithLoadsThatDrawLess, 1000, ScenarioCount * CycleCount);
    }

    [Fact]
    public void WhenLoadsAreInRandomCircuits_ThenEveryCycleKeepsTheRulesAndTheLimits()
    {
        // Arrange
        var random = new Random(20260602);

        // Act & Assert
        for (var index = 0; index < ScenarioCount; index++)
        {
            RunRandomScenario(random, index, RandomCircuits.Create(random));
        }

        // Circuits must have limited loads often enough.
        Assert.InRange(_cyclesWithLoadsLimitedByCircuits, 1000, ScenarioCount * CycleCount);
    }

    [Fact]
    public void WhenCircuitsHaveNoLimit_ThenTheyChangeNothing()
    {
        // Arrange
        var random = new Random(20260603);

        // Act & Assert
        for (var index = 0; index < ScenarioCount; index++)
        {
            RunRandomScenario(random, index, circuitsWithoutLimit: RandomCircuits.CreateWithoutLimit());
        }
    }

    /// <summary>
    /// Runs one site twice, the second time with another order of the input, and checks every cycle.
    /// Circuits without a limit are only added to the second run, so they must not make a difference.
    /// </summary>
    private void RunRandomScenario(
        Random random, int scenarioIndex, RandomCircuits? circuits = null, RandomCircuits? circuitsWithoutLimit = null)
    {
        var loads = Enumerable.Range(0, random.Next(1, 6)).Select(index => CreateLoad(random, $"Load{index}")).ToArray();
        loads = circuits?.Connect(random, loads) ?? loads;
        var scenario = new AllocationScenario(loads);
        var shuffled = new AllocationScenario((circuitsWithoutLimit?.Connect(random, loads) ?? loads).OrderBy(_ => random.Next()).ToArray())
        {
            Circuits = circuitsWithoutLimit?.Current ?? []
        };
        var surplus = (decimal)random.Next(0, 30000);
        var demands = loads.ToDictionary(load => load.Id, _ => PickDemand(random));

        for (var cycle = 0; cycle < CycleCount; cycle++)
        {
            if (random.Next(10) == 0)
            {
                var (id, mode) = (loads[random.Next(loads.Length)].Id, Pick(random, Modes));
                scenario.Change(load => load with { Mode = mode }, id);
                shuffled.Change(load => load with { Mode = mode }, id);
            }

            foreach (var load in scenario.Loads)
            {
                demands[load.Id] = random.Next(30) == 0 ? PickDemand(random) : demands[load.Id];
                var power = Measure(random, load.State.Setpoint, demands[load.Id]);
                scenario.Change(input => input with { Power = power }, load.Id);
                shuffled.Change(input => input with { Power = power }, load.Id);
            }

            surplus = random.Next(8) == 0 ? random.Next(-2000, 30000) : surplus + random.Next(-500, 500);
            var batteryRule = Pick(random, BatteryRules);
            var inputs = scenario.Loads;
            if (circuits is not null)
            {
                circuits.Change(random);
                scenario.Circuits = circuits.Current;
                shuffled.Circuits = [.. circuits.Current.OrderBy(_ => random.Next())];
            }

            scenario.RunFor(AllocationScenario.ControlInterval, surplus, batteryRule);
            shuffled.RunFor(AllocationScenario.ControlInterval, surplus, batteryRule);

            var results = inputs.Zip(scenario.Decisions, (load, decision) => new Result(load, decision, scenario.Now)).ToArray();
            if ((FindDependencyOnOrder(scenario, shuffled) ?? FindViolation(results, surplus) ?? FindCircuitViolation(circuits, results)) is { } violation)
            {
                Assert.Fail($"Scenario {scenarioIndex}, cycle {cycle}, surplus {surplus} W, {batteryRule}: {violation}\n{string.Join('\n', scenario.Circuits)}\n{string.Join('\n', results.AsEnumerable())}");
            }
        }
    }

    private string? FindViolation(Result[] results, decimal surplus)
    {
        var surplusResults = results.Where(result => result.FollowsSurplus).ToArray();
        _cyclesWithLoadsThatDrawLess += surplusResults.Any(result => result.TakenPower < result.Power) ? 1 : 0;

        var violation = FindUnsupportedPower(results) ?? FindPowerOfFullLoad(surplusResults);
        if (!surplusResults.Any(result => result.IsHeld && result.PowerAboveMinimum > 0))
        {
            _cyclesWithoutHeldPower++;
            violation ??= FindExcess(surplusResults, surplus) ?? FindUncoveredSetpoint(surplusResults, surplus);
        }

        if (!surplusResults.Any(result => result.IsHeld))
        {
            _cyclesWithoutHeldLoad++;
            violation ??= FindUnusedStep(surplusResults, surplus);
        }

        return violation;
    }

    private string? FindCircuitViolation(RandomCircuits? circuits, Result[] results)
    {
        _cyclesWithLoadsLimitedByCircuits += results.Any(result => result.Decision.Reason.Kind == LoadReasonKind.LimitedByCircuit) ? 1 : 0;
        return circuits?.FindOverload([.. results.Select(result => (result.Load, result.Decision))]) ??
            circuits?.FindUnusedRoom([.. results.Select(result => (result.Load, result.Decision))], [.. results.Where(result => result.IsHeld).Select(result => result.Load.Id)]);
    }

    private static string? FindUnsupportedPower(IEnumerable<Result> results) => results
        .Where(result => result.Decision.Setpoint is { Kind: LoadSetpointKind.Power, Power: var power } && !IsSupported(result.Model, power))
        .Select(result => $"{result.Load.Id} cannot draw its power.")
        .FirstOrDefault();

    private static bool IsSupported(LoadPowerModel model, decimal power) =>
        power >= model.MinimumPower && power <= model.MaximumPower && model.RoundDown(power) == power && model.RoundUp(power) == power;

    private static string? FindDependencyOnOrder(AllocationScenario scenario, AllocationScenario shuffled) => scenario.Decisions
        .Where(decision => decision != shuffled[decision.Id])
        .Select(decision => $"{decision.Id} gets {shuffled[decision.Id]} in another input order.")
        .FirstOrDefault();

    private static string? FindPowerOfFullLoad(IEnumerable<Result> results) => results
        .Where(result => result.PowerAboveMinimum > 0 && result.Decision.State.MeasuredDraw < Math.Min(result.Load.Options.ChangeThreshold, result.Model.MinimumPower / 2))
        .Select(result => $"{result.Load.Id} draws practically nothing but gets more than its minimum.")
        .FirstOrDefault();

    /// <summary>What the loads take for their minimum powers may exceed the surplus, but then no load takes more than for its minimum.</summary>
    private static string? FindExcess(Result[] results, decimal surplus)
    {
        var remaining = surplus - results.Sum(result => result.TakenPowerAtMinimum);
        var shared = results.Sum(result => result.TakenPower - result.TakenPowerAtMinimum);
        return shared > Math.Max(remaining, 0m) ? $"{shared} W are shared above the minimums, but only {remaining} W remain." : null;
    }

    /// <summary>A setpoint above the minimum must be covered also when the load draws all of it, while the others take what they need for their minimum.</summary>
    private static string? FindUncoveredSetpoint(Result[] results, decimal surplus)
    {
        var remaining = surplus - results.Sum(result => result.TakenPowerAtMinimum);
        return results
            .Where(result => result.PowerAboveMinimum > 0 && result.Power > remaining + result.TakenPowerAtMinimum)
            .Select(result => $"{result.Load.Id} gets a setpoint that the {remaining} W above the minimums do not cover.")
            .FirstOrDefault();
    }

    /// <summary>A full load cannot use a step either, but it needs no exception: it takes less than its minimum, so also less than its setpoint.</summary>
    private static string? FindUnusedStep(Result[] results, decimal surplus)
    {
        var rest = surplus - results.Sum(result => result.TakenPower);
        return results
            .Where(result => result.Decision.Reason.Kind == LoadReasonKind.OnSurplus && result.Power < result.Model.MaximumPower && result.TakenPower == result.Power)
            .Where(result => result.Model.RoundUp(result.Power + 0.001m) - result.Power <= rest)
            .Select(result => $"{result.Load.Id} could use a step of the {rest} W left over.")
            .FirstOrDefault();
    }

    private static LoadInput CreateLoad(Random random, string id) => AllocationScenario.CreateLoad(id) with
    {
        Mode = Pick(random, Modes),
        Priority = random.Next(1, 4),
        PowerModel = Pick(random, Models),
        FillLevel = random.Next(3) == 0 ? null : random.Next(0, 101) / 100m,
        Allowance = random.Next(0, 3) * 500m,
        Options = new LoadOptions
        {
            StartDelay = PickDuration(random),
            StopDelay = PickDuration(random),
            MinimumOnTime = PickDuration(random),
            MinimumOffTime = PickDuration(random),
            ChangeInterval = PickDuration(random),
            ChangeThreshold = random.Next(3) == 0 ? 1500m : 1m,
            WhenNoSurplus = random.Next(4) == 0 ? WhenNoSurplus.Minimum : WhenNoSurplus.Off
        }
    };

    /// <summary>What a load wants to draw in W, often less than its setpoint and sometimes nothing.</summary>
    private static decimal PickDemand(Random random) => random.Next(4) switch
    {
        0 => random.Next(0, 300),
        1 => random.Next(0, 11000),
        _ => decimal.MaxValue
    };

    /// <summary>The measured power, which can be unknown, a bit too high or below 0.</summary>
    private static decimal? Measure(Random random, LoadSetpoint setpoint, decimal demand) =>
        random.Next(20) == 0 ? null : Math.Min(setpoint.Power, demand) + random.Next(-20, 50);

    private static TimeSpan PickDuration(Random random) => random.Next(0, 5) * AllocationScenario.ControlInterval;

    private static T Pick<T>(Random random, ImmutableArray<T> values) => values[random.Next(values.Length)];

    /// <summary>What one load got in a cycle, with its input of that cycle.</summary>
    private sealed record Result(LoadInput Load, LoadDecision Decision, DateTimeOffset Now)
    {
        public LoadPowerModel Model => Load.PowerModel!;

        public decimal Power => Decision.Setpoint.Power;

        public decimal PowerAboveMinimum => Power > 0 ? Power - Model.MinimumPower : 0m;

        /// <summary>What the load takes from the surplus.</summary>
        public decimal TakenPower => Math.Min(Power, Decision.State.MeasuredDraw ?? Power);

        /// <summary>What the load takes from the surplus for its minimum power.</summary>
        public decimal TakenPowerAtMinimum => Power > 0 ? Math.Min(Model.MinimumPower, Decision.State.MeasuredDraw ?? Model.MinimumPower) : 0m;

        public bool FollowsSurplus => Load.Mode == FlexibleLoadMode.Optimize;

        /// <summary>Whether the interval or the threshold may have kept the power. A threshold of 1 W is below every step, so it never does.</summary>
        public bool IsHeld => Power > 0 && Decision.Setpoint == Load.State.Setpoint &&
            (Now < Load.State.ChangedAt + Load.Options.ChangeInterval || Load.Options.ChangeThreshold > 1m);
    }
}
