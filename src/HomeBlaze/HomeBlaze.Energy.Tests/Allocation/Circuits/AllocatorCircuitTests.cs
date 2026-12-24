using System.Globalization;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation.Circuits;

/// <summary>
/// How loads that follow the surplus stay within the limits of their circuits.
/// </summary>
public class AllocatorCircuitTests
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MinimumOffTime = TimeSpan.FromMinutes(10);
    private static readonly ContinuousPowerModel OnePhaseModel = new(1380m, 3680m, 230m, 1);

    [Fact]
    public void WhenTwoLoadsShareACircuit_ThenTheySplitItEvenly()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B")) { Circuits = [CreateCircuit(current: 16m)] };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 5520m, 5520m);
        Assert.All(scenario.Decisions, decision => Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), decision.Reason));
    }

    [Fact]
    public void WhenTheLoadsAreHeldByTheirInterval_ThenTheCircuitStaysTheReason()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B")) { Circuits = [CreateCircuit(current: 16m)] };
        var reasons = new List<LoadReasonKind>();

        // Act
        for (var cycle = 0; cycle < 3; cycle++)
        {
            scenario.RunFor(AllocationScenario.ControlInterval, 20000m);
            reasons.AddRange(scenario.Decisions.Select(decision => decision.Reason.Kind));
        }

        // Assert
        Assert.All(reasons, reason => Assert.Equal(LoadReasonKind.LimitedByCircuit, reason));
    }

    [Fact]
    public void WhenOneLoadUsesTheWholeCircuit_ThenItsMaximumFitsExactly()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A")) { Circuits = [CreateCircuit(current: 16m)] };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 11040m);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenALoadOfTheGroupIsInAnotherCircuit_ThenItGetsWhatTheOthersCannotUse()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A"), CreateRunning("B", circuit: "Other"), CreateRunning("C"), CreateRunning("D", circuit: null))
        {
            Circuits = [CreateCircuit(current: 16m), CreateCircuit("Other", power: 7000m)]
        };

        // Act
        scenario.Run(28300m);

        // Assert
        AssertPowers(scenario, 5520m, 6900m, 5520m, 10350m);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario["D"].Reason);
    }

    [Fact]
    public void WhenLoadsOfDifferentPrioritiesShareACircuit_ThenTheFirstGetsWhatTheMinimumsLeave()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A") with { Priority = 2 }, CreateRunning("B")) { Circuits = [CreateCircuit(current: 16m)] };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 4140m, 6900m);
    }

    [Fact]
    public void WhenTheFirstPriorityIsLimitedByItsCircuit_ThenTheNextGetsTheSurplus()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B", circuit: null) with { Priority = 2 })
        {
            Circuits = [CreateCircuit(current: 10m)]
        };

        // Act
        scenario.Run(15000m);

        // Assert
        AssertPowers(scenario, 6900m, 7590m);
        Assert.Equal([LoadReasonKind.LimitedByCircuit, LoadReasonKind.OnSurplus], scenario.Decisions.Select(decision => decision.Reason.Kind));
    }

    [Fact]
    public void WhenTheSurplusAlsoCoversNoMore_ThenTheCircuitIsNotTheReason()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B")) { Circuits = [CreateCircuit(current: 16m)] };

        // Act
        scenario.Run(11100m);

        // Assert
        AssertPowers(scenario, 5520m, 5520m);
        Assert.All(scenario.Decisions, decision => Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), decision.Reason));
    }

    [Theory]
    [InlineData(5000, 16)]
    [InlineData(null, 7)]
    public void WhenTheParentIsTighter_ThenItsLimitCounts(int? parentPower, int parentCurrent)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"))
        {
            Circuits = [CreateCircuit(current: 16m, parent: "Middle"), CreateCircuit("House", parentPower, parentCurrent), CreateCircuit("Middle", parent: "House")]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 4830m);
    }

    [Fact]
    public void WhenLoadsInDifferentCircuitsHaveTheSameParent_ThenTheySplitItEvenly()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B", circuit: "Other"))
        {
            Circuits = [CreateCircuit(current: 16m, parent: "House"), CreateCircuit("Other", current: 16m, parent: "House"), CreateCircuit("House", current: 20m)]
        };

        // Act
        scenario.Run(30000m);

        // Assert
        AssertPowers(scenario, 6900m, 6900m);
    }

    [Fact]
    public void WhenASmallLoadCannotUseItsShareOfACircuit_ThenTheOthersStayEven()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A"),
            CreateRunning("Small", 1000m) with { PowerModel = new ContinuousPowerModel(1000m, 1010m, 1m, 3) },
            CreateRunning("B", circuit: "House"))
        {
            Circuits = [CreateCircuit(power: 10000m, parent: "House"), CreateCircuit("House", power: 17570m)]
        };

        // Act
        scenario.Run(30000m);

        // Assert
        AssertPowers(scenario, 8280m, 1010m, 8280m);
    }

    [Fact]
    public void WhenAOnePhaseLoadDrawsTheWholeCurrent_ThenNothingIsLeftForAThreePhaseLoad()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A", 3680m) with { PowerModel = new ContinuousPowerModel(3680m, 3680m, 1m, 1) }, AllocationScenario.CreateLoad("B") with { Circuit = "Wallboxes" })
        {
            Circuits = [CreateCircuit(current: 16m)]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 3680m, 0m);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), scenario["B"].Reason);
    }

    [Fact]
    public void WhenLoadsWithDifferentPhasesShareACircuit_ThenEachPhaseStaysWithinTheLimit()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 1380m) with { PowerModel = OnePhaseModel }, CreateRunning("B"))
        {
            Circuits = [CreateCircuit(current: 16m)]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 2070m, 4830m);
    }

    [Fact]
    public void WhenOtherConsumersDraw_ThenTheyReduceTheirCircuitAndItsParents()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B", circuit: "House"))
        {
            Circuits = [CreateCircuit(current: 16m, parent: "House", unmanaged: 3000m), CreateCircuit("House", power: 20000m, unmanaged: 1000m)]
        };

        // Act
        scenario.Run(30000m);

        // Assert
        AssertPowers(scenario, 7590m, 8280m);
    }

    [Fact]
    public void WhenALimitAppears_ThenTheLoadsReduceInTheSameCycle()
    {
        // Arrange
        var options = new LoadOptions { ChangeThreshold = 5000m, ChangeInterval = TimeSpan.FromHours(1) };
        var scenario = new AllocationScenario(
            CreateRunning("A", 8280m) with { Options = options }, CreateRunning("B", 8280m) with { Options = options, Priority = 2 });
        scenario.Circuits = [CreateCircuit()];
        scenario.Run(17000m);
        var before = scenario.Decisions;
        scenario.Circuits = [CreateCircuit(current: 16m)];

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 17000m);

        // Assert
        Assert.All(before, decision => Assert.Equal(LoadSetpoint.OfPower(8280m), decision.Setpoint));
        AssertPowers(scenario, 6900m, 4140m);
    }

    [Fact]
    public void WhenALoadIsHeldByItsInterval_ThenItsPowerIsReservedInTheCircuit()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A"), AllocationScenario.CreateRunningLoad("B", 6210m, TimeSpan.FromSeconds(30)) with { Priority = 2, Circuit = "Wallboxes" })
        {
            Circuits = [CreateCircuit(current: 16m)]
        };

        // Act
        scenario.Run(20000m);
        var held = scenario.Decisions;
        scenario.RunFor(TimeSpan.FromMinutes(3), 20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(4830m), LoadSetpoint.OfPower(6210m)], held.Select(decision => decision.Setpoint));
        AssertPowers(scenario, 6900m, 4140m);
    }

    [Fact]
    public void WhenALoadIsHeldAtItsMaximum_ThenTheCircuitIsNotItsReason()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 11040m, TimeSpan.FromSeconds(30)) with { Circuit = "Wallboxes" }, CreateRunning("B"))
        {
            Circuits = [CreateCircuit(current: 22m)]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 11040m, 4140m);
        Assert.Equal([LoadReasonKind.OnSurplus, LoadReasonKind.LimitedByCircuit], scenario.Decisions.Select(decision => decision.Reason.Kind));
    }

    [Fact]
    public void WhenTheCircuitHasRoomForOneMinimum_ThenTheSecondGoesOffAtOnceAndWaits()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B")) { Circuits = [CreateCircuit(current: 16m)] };
        scenario.Run(20000m);
        scenario.Circuits = [CreateCircuit(current: 11m)];

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);
        var reduced = scenario.Decisions;
        scenario.RunFor(TimeSpan.FromHours(1), 20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(5520m), LoadSetpoint.Off], reduced.Select(decision => decision.Setpoint));
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), reduced[1].Reason);
        AssertPowers(scenario, 7590m, 0m);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), scenario["B"].Reason);
    }

    [Fact]
    public void WhenALoadOfAHigherPriorityStarts_ThenItTakesTheRoomOfTheOther()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A") with { Priority = 2 }, AllocationScenario.CreateLoad("B") with { Circuit = "Wallboxes" })
        {
            Circuits = [CreateCircuit(current: 11m)]
        };

        // Act
        scenario.Run(20000m);
        var delayed = scenario.Decisions;
        scenario.RunFor(TimeSpan.FromMinutes(5), 20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(7590m), LoadSetpoint.Off], delayed.Select(decision => decision.Setpoint));
        Assert.Equal(LoadReasonKind.StartingSoon, delayed[1].Reason.Kind);
        AssertPowers(scenario, 0m, 7590m);
    }

    [Fact]
    public void WhenTheCircuitHasRoomAgain_ThenTheStartDelayBeginsThere()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), AllocationScenario.CreateLoad("B") with { Circuit = "Wallboxes" })
        {
            Circuits = [CreateCircuit(current: 11m)]
        };
        scenario.Run(20000m);
        var atOnce = scenario["B"];
        scenario.RunFor(TimeSpan.FromMinutes(20), 20000m);
        var waiting = scenario["B"];
        scenario.Circuits = [CreateCircuit(current: 16m)];

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);
        var withRoom = scenario["B"];
        var roomSince = scenario.Now;
        scenario.RunFor(StartDelay - AllocationScenario.ControlInterval, 20000m);
        var beforeEnd = scenario["B"];
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), atOnce.Reason);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), waiting.Reason);
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, roomSince + StartDelay), withRoom.Reason);
        Assert.Equal(withRoom.Reason, beforeEnd.Reason);
        AssertPowers(scenario, 5520m, 5520m);
    }

    [Fact]
    public void WhenTheRoomIsInterrupted_ThenTheStartDelayBeginsAgain()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad("A") with { Circuit = "Wallboxes" }) { Circuits = [CreateCircuit(current: 16m)] };
        scenario.Run(20000m);
        scenario.RunFor(StartDelay - AllocationScenario.ControlInterval, 20000m);
        scenario.Circuits = [CreateCircuit(current: 5m)];
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);
        scenario.Circuits = [CreateCircuit(current: 16m)];

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, scenario.Now + StartDelay), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenTheLoadStartsWithoutSurplus_ThenItNeedsNoDelayForTheRoomEither()
    {
        // Arrange
        var options = new LoadOptions { ChangeThreshold = 690m, WhenNoSurplus = WhenNoSurplus.Minimum };
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad("A") with { Circuit = "Wallboxes", Options = options })
        {
            Circuits = [CreateCircuit(current: 5m)]
        };
        scenario.Run(0m);
        scenario.Circuits = [CreateCircuit(current: 16m)];

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        AssertPowers(scenario, 4140m);
    }

    [Fact]
    public void WhenTheCircuitStoppedALoad_ThenItStaysOffForItsMinimumOffTime()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A")) { Circuits = [CreateCircuit(current: 16m, unmanaged: 7000m)] };
        scenario.Run(20000m);
        var stopped = scenario.Decision;
        var stoppedAt = scenario.Now;
        scenario.Circuits = [CreateCircuit(current: 16m, unmanaged: 6900m)];

        // Act
        scenario.RunFor(MinimumOffTime - AllocationScenario.ControlInterval, 20000m);
        var beforeEnd = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, stopped.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), stopped.Reason);
        Assert.Equal(LoadSetpoint.Off, beforeEnd.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingAfterStop, stoppedAt + MinimumOffTime), beforeEnd.Reason);
        AssertPowers(scenario, 4140m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenTheSurplusIsMissingAsWell_ThenTheLoadWaitsForSurplus(bool isRunning)
    {
        // Arrange
        var load = isRunning ? CreateRunning("A") : AllocationScenario.CreateLoad("A") with { Circuit = "Wallboxes" };
        var scenario = new AllocationScenario(load) { Circuits = [CreateCircuit(power: 4000m)] };

        // Act
        scenario.Run(3000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingForSurplus), scenario.Decision.Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenTheLoadNeedsNoSurplusForItsMinimum_ThenOnlyTheCircuitHoldsItBack(bool isRunning)
    {
        // Arrange
        var load = isRunning ? CreateRunning("A") : AllocationScenario.CreateLoad("A") with { Circuit = "Wallboxes" };
        var options = new LoadOptions { ChangeThreshold = 690m, WhenNoSurplus = WhenNoSurplus.Minimum };
        var scenario = new AllocationScenario(load with { Options = options }) { Circuits = [CreateCircuit(power: 4000m)] };

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenALoadRunsOnTheBattery_ThenTheCircuitStillLimitsTheOthers()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A"), CreateRunning("B")) { Circuits = [CreateCircuit(current: 11m)] };

        // Act
        scenario.Run(0m, BatteryRule.KeepsLoadsRunning);

        // Assert
        AssertPowers(scenario, 4140m, 0m);
        Assert.Equal([LoadReasonKind.OnBattery, LoadReasonKind.LimitedByCircuit], scenario.Decisions.Select(decision => decision.Reason.Kind));
    }

    [Theory]
    [InlineData(true, true, 10350)]
    [InlineData(false, false, 6900)]
    [InlineData(true, false, 6900)]
    [InlineData(false, true, 6900)]
    public void WhenAFullCarIsInTheCircuit_ThenItCountsWithItsDrawOnlyWhereTheDevicesKeepTheLimit(bool isEnforced, bool isParentEnforced, int expectedPower)
    {
        // Arrange
        var full = CreateRunning("A");
        var scenario = new AllocationScenario(full with { State = full.State with { MeasuredDraw = 200m } }, CreateRunning("B"))
        {
            Circuits =
            [
                CreateCircuit(current: 16m, parent: "House") with { IsEnforcedByDevices = isEnforced },
                CreateCircuit("House", current: 16m) with { IsEnforcedByDevices = isParentEnforced }
            ]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        AssertPowers(scenario, 4140m, expectedPower);
        Assert.Equal(new LoadReason(LoadReasonKind.DrawsLess), scenario["A"].Reason);
    }

    [Theory]
    [InlineData(4500, 6210)]
    [InlineData(1000, 9660)]
    public void WhenALoadDrawsAPartInACircuitOfTheDevices_ThenItKeepsItsEvenShareAndTheOtherGetsTheRest(int draw, int expectedPower)
    {
        // Arrange
        var partial = CreateRunning("A", 5520m);
        var scenario = new AllocationScenario(partial with { State = partial.State with { MeasuredDraw = draw } }, CreateRunning("B", 5520m))
        {
            Circuits = [CreateCircuit(current: 16m) with { IsEnforcedByDevices = true }]
        };
        scenario.Change(load => load with { Power = draw }, "A");

        // Act
        scenario.Run(20000m);
        var first = scenario.Decisions;
        scenario.RunFor(TimeSpan.FromMinutes(30), 20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(5520m), LoadSetpoint.OfPower(expectedPower)], first.Select(decision => decision.Setpoint));
        AssertPowers(scenario, 5520m, expectedPower);
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(2005)]
    [InlineData(3010)]
    [InlineData(4700)]
    public void WhenAModelIsImprecise_ThenTheSharingEndsWithinTheLimit(int limit)
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A", 1000m) with { PowerModel = new ImprecisePowerModel() },
            CreateRunning("B", 1000m) with { PowerModel = new ImprecisePowerModel() })
        {
            Circuits = [CreateCircuit(power: limit)]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        Assert.InRange(scenario.Decisions.Sum(decision => decision.Setpoint.Power), 2000m, limit);
    }

    [Theory]
    [InlineData("1", "House")]
    [InlineData("1", "Boiler")]
    [InlineData("0.01", "House")]
    [InlineData("0.01", "Boiler")]
    public void WhenALoadHasFineSteps_ThenTheRoundsDoNotDependOnThem(string resolution, string circuitOfFineLoad)
    {
        // Arrange
        var model = new CountingPowerModel(new ContinuousPowerModel(1000m, 11000m, decimal.Parse(resolution, CultureInfo.InvariantCulture), 3));
        var scenario = new AllocationScenario(
            CreateRunning("A"), CreateRunning("B"), CreateRunning("C", 1000m, circuitOfFineLoad) with { PowerModel = model })
        {
            Circuits =
            [
                CreateCircuit(power: 8290m, parent: "House"), CreateCircuit("House", power: 18000m), CreateCircuit("Boiler", power: 8000m, parent: "House")
            ]
        };

        // Act
        scenario.Run(17000m);

        // Assert
        AssertPowers(scenario, 4140m, 4140m, circuitOfFineLoad == "House" ? 8720m : 8000m);
        Assert.InRange(model.Calls, 1, 100);
    }

    private static CircuitInput CreateCircuit(
        string name = "Wallboxes", decimal? power = null, decimal? current = null, string? parent = null, decimal unmanaged = 0m) =>
        new(name, parent, power, current, IsEnforcedByDevices: false, unmanaged);

    private static LoadInput CreateRunning(string id, decimal power = 4140m, string? circuit = "Wallboxes") =>
        AllocationScenario.CreateRunningLoad(id, power, TimeSpan.FromMinutes(10)) with { Circuit = circuit };

    private static void AssertPowers(AllocationScenario scenario, params decimal[] expected) =>
        Assert.Equal(expected, scenario.Decisions.Select(decision => decision.Setpoint.Power));
}
