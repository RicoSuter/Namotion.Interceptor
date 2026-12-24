using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

/// <summary>
/// How loads that draw less than their setpoint are detected and pass the surplus on.
/// </summary>
public class AllocatorDrawTests
{
    private static readonly TimeSpan StopDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(5);

    [Fact]
    public void WhenTheCarIsFull_ThenTheNextLoadGetsTheSurplus()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 7590m, draws: 200m), CreateSecond("B"));
        scenario.Run(8000m);

        // Act
        scenario.RunFor(StopDelay - AllocationScenario.ControlInterval, 8000m);
        var beforeDetection = scenario.Decisions;
        scenario.RunFor(AllocationScenario.ControlInterval, 8000m);
        var detected = scenario.Decisions;
        scenario.RunFor(StartDelay - AllocationScenario.ControlInterval, 8000m);
        var beforeStart = scenario["B"];
        scenario.RunFor(AllocationScenario.ControlInterval, 8000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(7590m), LoadSetpoint.Off], beforeDetection.Select(decision => decision.Setpoint));
        Assert.Equal([LoadReasonKind.OnSurplus, LoadReasonKind.WaitingForSurplus], beforeDetection.Select(decision => decision.Reason.Kind));
        Assert.Equal([LoadSetpoint.OfPower(4140m), LoadSetpoint.Off], detected.Select(decision => decision.Setpoint));
        Assert.Equal([LoadReasonKind.DrawsLess, LoadReasonKind.StartingSoon], detected.Select(decision => decision.Reason.Kind));
        Assert.Equal(LoadSetpoint.Off, beforeStart.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(7590m), scenario["B"].Setpoint);
    }

    [Theory]
    [InlineData(690)]
    [InlineData(5000)]
    public void WhenTheLoadDrawsAtLeastAStep_ThenItsSetpointStaysItsShare(int draw)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 8970m, draws: draw));
        DetectFirst(scenario, 9000m);

        // Act
        scenario.RunFor(TimeSpan.FromHours(1), 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(8970m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.DrawsLess), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenTheLoadDrawsLessThanAStep_ThenItsSetpointIsItsMinimumAtOnce()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 8970m, draws: 689m) with
        {
            Options = new LoadOptions { ChangeThreshold = 690m, ChangeInterval = TimeSpan.FromHours(1) }
        });

        // Act
        DetectFirst(scenario, 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenALoadWithWideStepsDrawsLess_ThenItsSetpointStaysItsShareAndTheNextLoadGetsTheRest()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A", 3500m, draws: 1500m) with { PowerModel = new ContinuousPowerModel(1000m, 3500m, 1000m, 3) },
            CreateRunning("B", 4140m) with { Priority = 2 });

        // Act
        DetectFirst(scenario, 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(3500m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(6900m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheLoadDrawsItsSetpointAgain_ThenItCountsWithItsSetpoint()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 8970m, draws: 5000m));
        DetectFirst(scenario, 9000m);
        SetDraw(scenario, "A", 8300m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(8970m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
        AssertNoDrawState(scenario.Decision.State);
    }

    [Theory]
    [InlineData(5500)]
    [InlineData(4500)]
    public void WhenTheDrawChanges_ThenTheNextLoadGetsWhatIsReallyLeft(int laterDraw)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 7590m, draws: 5000m), CreateRunning("B", 4140m) with { Priority = 2 });
        DetectFirst(scenario, 12000m);
        var first = scenario.Decisions;
        scenario.RunFor(TimeSpan.FromMinutes(2), 12000m);
        SetDraw(scenario, "A", laterDraw);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 12000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(7590m), LoadSetpoint.OfPower(6900m)], first.Select(decision => decision.Setpoint));
        Assert.Equal(LoadSetpoint.OfPower(7590m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(laterDraw == 5500 ? 6210m : 6900m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheSurplusHoldsTheLoadBelowItsDraw_ThenItStillCountsWithItAfterwards()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 9660m, draws: 7000m), CreateRunning("B", 4140m) with { Priority = 2 });
        DetectFirst(scenario, 14000m);
        scenario.RunFor(AllocationScenario.ControlInterval, 9000m);
        SetDraw(scenario, "A", 4830m);
        scenario.RunFor(TimeSpan.FromMinutes(10), 9000m);
        var clouded = scenario.Decisions;

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 14000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(4830m), LoadSetpoint.OfPower(4140m)], clouded.Select(decision => decision.Setpoint));
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), clouded[0].Reason);
        Assert.Equal([LoadSetpoint.OfPower(9660m), LoadSetpoint.OfPower(6900m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal(7000m, scenario["A"].State.MeasuredDraw);
    }

    [Fact]
    public void WhenTheLoadGetsFullWhileTheSurplusHoldsItBelowItsDraw_ThenTheNextLoadGetsWhatIsLeft()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A", 9660m, draws: 7000m),
            CreateRunning("B", 1380m) with { Priority = 2, PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) });
        DetectFirst(scenario, 12000m);
        scenario.RunFor(AllocationScenario.ControlInterval, 5520m);
        SetDraw(scenario, "A", 200m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(2), 5520m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(4140m), LoadSetpoint.OfPower(3680m)], scenario.Decisions.Select(decision => decision.Setpoint));
    }

    [Fact]
    public void WhenAReadingIsMissing_ThenTheLoadCountsWithItsLastDraw()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 7590m, draws: 200m), CreateRunning("B", 7590m) with { Priority = 2 });
        DetectFirst(scenario, 8000m);
        SetDraw(scenario, "A", null);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(10), 8000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(4140m), LoadSetpoint.OfPower(7590m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal(new LoadReason(LoadReasonKind.DrawsLess), scenario["A"].Reason);
    }

    [Fact]
    public void WhenAReadingIsMissingDuringTheDelay_ThenTheDelayGoesOn()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 7590m, draws: 200m));
        scenario.Run(8000m);
        SetDraw(scenario, "A", null);
        scenario.RunFor(StopDelay, 8000m);
        var missing = scenario.Decision;
        SetDraw(scenario, "A", 200m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 8000m);

        // Assert
        Assert.Null(missing.State.MeasuredDraw);
        Assert.Equal(200m, scenario.Decision.State.MeasuredDraw);
    }

    [Fact]
    public void WhenTheClockIsSetBack_ThenTheDelayStartsAgain()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 8970m, draws: 5000m));
        scenario.Run(9000m);
        scenario.RunFor(TimeSpan.FromMinutes(4), 9000m);
        scenario.SetClockBack(TimeSpan.FromHours(2));

        // Act
        scenario.Run(9000m);

        // Assert
        Assert.Equal(scenario.Now, scenario.Decision.State.DrawsLessSince);
    }

    [Fact]
    public void WhenAFullCarSharesAGroup_ThenTheOtherGetsAllItDoesNotDraw()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 4140m, draws: 200m), CreateRunning("B", 4140m));

        // Act
        DetectFirst(scenario, 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(8280m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenAFullCarSharesAGroupWithAHighThreshold_ThenTheThresholdAppliesToTheFinalShare()
    {
        // Arrange
        var options = new LoadOptions { ChangeThreshold = 2760m };
        var scenario = new AllocationScenario(
            CreateRunning("A", 7590m, draws: 200m),
            CreateRunning("B", 4830m) with { Options = options });
        scenario.Change(load => load with { State = load.State with { MeasuredDraw = 200m } }, "A");

        // Act
        scenario.Run(14000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(11040m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheReadingIsLateAfterARaise_ThenItCountsWithItsSetpoint()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 4830m, draws: 4830m));
        scenario.Run(9000m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(3), 9000m);
        var late = scenario.Decision;
        SetDraw(scenario, "A", 8970m);
        scenario.RunFor(TimeSpan.FromMinutes(10), 9000m);

        // Assert
        Assert.NotNull(late.State.DrawsLessSince);
        Assert.Equal(LoadSetpoint.OfPower(8970m), late.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(8970m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
        Assert.Null(scenario.Decision.State.DrawsLessSince);
        Assert.Null(scenario.Decision.State.MeasuredDraw);
    }

    [Fact]
    public void WhenALoadWithOnePowerIsSatisfied_ThenItStaysOnAndPassesTheSurplusOn()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A", 2000m, draws: 0m) with { PowerModel = new ContinuousPowerModel(2000m, 2000m, 1m, 1) }, CreateSecond("B"));
        DetectFirst(scenario, 5000m);
        var detected = scenario.Decisions;

        // Act
        scenario.RunFor(StartDelay, 5000m);

        // Assert
        Assert.Equal([LoadReasonKind.DrawsLess, LoadReasonKind.StartingSoon], detected.Select(decision => decision.Reason.Kind));
        Assert.Equal(LoadSetpoint.OfPower(2000m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario["B"].Setpoint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(8281)]
    [InlineData(9500)]
    public void WhenThePowerIsUnknownOrNotFarEnoughBelowTheSetpoint_ThenItCountsWithItsSetpoint(int? power)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 8970m, draws: power));

        // Act
        scenario.Run(9000m);
        scenario.RunFor(TimeSpan.FromHours(1), 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(8970m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
        Assert.Null(scenario.Decision.State.MeasuredDraw);
    }

    [Fact]
    public void WhenTheSurplusNoLongerCoversTheMinimumOfAFullCar_ThenItSaysSoAndGoesOffButStaysKnownAsFull()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 7590m, draws: 200m));
        DetectFirst(scenario, 8000m);

        // Act
        scenario.RunFor(StopDelay, 1000m);
        var stopping = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 1000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), stopping.Setpoint);
        Assert.Equal(LoadReasonKind.StoppingSoon, stopping.Reason.Kind);
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(200m, scenario.Decision.State.MeasuredDraw);
        Assert.Null(scenario.Decision.State.DrawsLessSince);
    }

    [Fact]
    public void WhenALoadThatDrawsAPartGoesOff_ThenItForgetsItsDraw()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 7590m, draws: 5000m));
        DetectFirst(scenario, 8000m);

        // Act
        scenario.RunFor(StopDelay + AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        AssertNoDrawState(scenario.Decision.State);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void WhenAFullCarStartsAgain_ThenTheOtherStartsInTheSameCycle(int otherPriority)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 4140m, draws: 200m), CreateSecond("B") with { Priority = otherPriority });
        StopFullCar(scenario);

        // Act
        scenario.RunFor(StartDelay, 5500m);
        var beforeStart = scenario.Decisions;
        scenario.RunFor(AllocationScenario.ControlInterval, 5500m);

        // Assert
        Assert.All(beforeStart, decision => Assert.Equal(LoadReasonKind.StartingSoon, decision.Reason.Kind));
        Assert.Equal([LoadSetpoint.OfPower(4140m), LoadSetpoint.OfPower(4830m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal([LoadReasonKind.DrawsLess, LoadReasonKind.OnSurplus], scenario.Decisions.Select(decision => decision.Reason.Kind));
        Assert.Equal(200m, scenario["A"].State.MeasuredDraw);
        Assert.Null(scenario["A"].State.DrawsLessSince);
    }

    [Fact]
    public void WhenAFullCarDrawsAfterItStartsAgain_ThenItCountsWithItsSetpointFromTheFirstReading()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 4140m, draws: 200m));
        StopFullCar(scenario);
        SetDraw(scenario, "A", null);
        scenario.RunFor(StartDelay + AllocationScenario.ControlInterval, 5500m);
        var started = scenario.Decision;
        SetDraw(scenario, "A", 4100m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 5500m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.DrawsLess), started.Reason);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
        AssertNoDrawState(scenario.Decision.State);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Off, true)]
    [InlineData(FlexibleLoadMode.Optimize, false)]
    public void WhenAWaitingFullCarIsSwitchedOffOrNotReady_ThenItIsNoLongerKnownAsFull(FlexibleLoadMode mode, bool isReady)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 4140m, draws: 200m));
        StopFullCar(scenario);
        scenario.Change(load => load with { Mode = mode, IsReady = isReady }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 5500m);

        // Assert
        AssertNoDrawState(scenario.Decision.State);
    }

    [Fact]
    public void WhenAFullLoadWithOnePowerStartsAgain_ThenTheOtherStartsInTheSameCycle()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateRunning("A", 2000m, draws: 0m) with { PowerModel = new ContinuousPowerModel(2000m, 2000m, 1m, 1) }, CreateSecond("B"));
        StopFullCar(scenario);

        // Act
        scenario.RunFor(StartDelay + AllocationScenario.ControlInterval, 4500m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(2000m), LoadSetpoint.OfPower(4140m)], scenario.Decisions.Select(decision => decision.Setpoint));
    }

    [Theory]
    [InlineData(WhenNoSurplus.Minimum, 0, "NoBattery")]
    [InlineData(WhenNoSurplus.Off, 4000, "NoBattery")]
    [InlineData(WhenNoSurplus.Off, 0, "KeepsLoadsRunning")]
    public void WhenAFullCarKeepsRunningWithoutSurplus_ThenItOnlyTakesWhatItDraws(
        WhenNoSurplus whenNoSurplus, int allowance, string ruleName)
    {
        // Arrange
        var rule = Enum.Parse<BatteryRule>(ruleName);
        var scenario = new AllocationScenario(
            CreateRunning("A", 7590m, draws: 200m) with
            {
                Options = new LoadOptions { ChangeThreshold = 690m, WhenNoSurplus = whenNoSurplus },
                Allowance = allowance
            },
            CreateRunning("B", 1380m) with { Priority = 2, PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) });
        DetectFirst(scenario, 11000m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(20), 2000m, rule);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(4140m), LoadSetpoint.OfPower(1610m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal([LoadReasonKind.DrawsLess, LoadReasonKind.OnSurplus], scenario.Decisions.Select(decision => decision.Reason.Kind));
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Off, true, false)]
    [InlineData(FlexibleLoadMode.Normal, true, false)]
    [InlineData(FlexibleLoadMode.Fast, true, false)]
    [InlineData(FlexibleLoadMode.Optimize, false, false)]
    [InlineData(FlexibleLoadMode.Optimize, true, true)]
    public void WhenTheLoadNoLongerFollowsTheSurplus_ThenItForgetsAPartialDraw(FlexibleLoadMode mode, bool isReady, bool requestsFastPower)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateRunning("A", 7590m, draws: 5000m));
        DetectFirst(scenario, 8000m);
        scenario.Change(load => load with { Mode = mode, IsReady = isReady, RequestsFastPower = requestsFastPower }, "A");

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(10), 8000m);

        // Assert
        Assert.NotEqual(LoadReasonKind.DrawsLess, scenario.Decision.Reason.Kind);
        AssertNoDrawState(scenario.Decision.State);
    }

    private static LoadInput CreateRunning(string id, decimal power, decimal? draws = null) =>
        AllocationScenario.CreateRunningLoad(id, power, TimeSpan.FromMinutes(10)) with { Power = draws };

    private static LoadInput CreateSecond(string id) => AllocationScenario.CreateLoad(id) with { Priority = 2 };

    private static void SetDraw(AllocationScenario scenario, string id, decimal? power) =>
        scenario.Change(load => load with { Power = power }, id);

    /// <summary>Runs until the first load, which draws less from the start, counts with its draw.</summary>
    private static void DetectFirst(AllocationScenario scenario, decimal surplus)
    {
        scenario.Run(surplus);
        scenario.RunFor(StopDelay, surplus);
        Assert.Equal(scenario.Loads[0].Power, scenario.Decisions[0].State.MeasuredDraw);
    }

    /// <summary>Runs until the full load A is off for lack of surplus, and its minimum off time has passed.</summary>
    private static void StopFullCar(AllocationScenario scenario)
    {
        DetectFirst(scenario, 5500m);
        scenario.RunFor(StopDelay + AllocationScenario.ControlInterval + TimeSpan.FromMinutes(10), 0m);
        Assert.Equal(LoadSetpoint.Off, scenario["A"].Setpoint);
        SetDraw(scenario, "A", 0m);
    }

    private static void AssertNoDrawState(LoadState state)
    {
        Assert.Null(state.MeasuredDraw);
        Assert.Null(state.DrawsLessSince);
    }
}
