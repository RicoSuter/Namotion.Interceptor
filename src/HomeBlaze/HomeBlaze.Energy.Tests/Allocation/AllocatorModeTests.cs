using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

public class AllocatorModeTests
{
    [Fact]
    public void WhenModeIsOff_ThenARunningLoadIsOffAtOnce()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromSeconds(30));
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Off });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.SwitchedOff), scenario.Decision.Reason);
        Assert.Equal(scenario.Now, scenario.Decision.State.SwitchedAt);
        Assert.Equal(scenario.Now, scenario.Decision.State.ChangedAt);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal, false, null, null, LoadReasonKind.Normal)]
    [InlineData(FlexibleLoadMode.Fast, false, null, 11040, LoadReasonKind.Fast)]
    [InlineData(FlexibleLoadMode.Optimize, true, 0.2, 11040, LoadReasonKind.BelowMinimumLevel)]
    [InlineData(FlexibleLoadMode.Optimize, true, null, 11040, LoadReasonKind.UnknownLevel)]
    public void WhenModeIsNormalOrFastOrFastPowerIsRequested_ThenTheLoadRunsAtOnceWithoutSurplus(
        FlexibleLoadMode mode, bool requestsFastPower, double? fillLevel, int? expectedPower, LoadReasonKind expectedReason)
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Off });
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);
        scenario.Change(load => load with { Mode = mode, RequestsFastPower = requestsFastPower, FillLevel = (decimal?)fillLevel });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(expectedPower is { } power ? LoadSetpoint.OfPower(power) : LoadSetpoint.Normal, scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(expectedReason), scenario.Decision.Reason);
        Assert.Equal(scenario.Now, scenario.Decision.State.SwitchedAt);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Off, LoadReasonKind.SwitchedOff)]
    [InlineData(FlexibleLoadMode.Normal, LoadReasonKind.Normal)]
    [InlineData(FlexibleLoadMode.Fast, LoadReasonKind.Fast)]
    public void WhenFastPowerIsRequestedInAnotherMode_ThenTheModeDecides(FlexibleLoadMode mode, LoadReasonKind expectedReason)
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Mode = mode, RequestsFastPower = true });

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal(expectedReason, scenario.Decision.Reason.Kind);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal)]
    [InlineData(FlexibleLoadMode.Fast)]
    public void WhenARunningLoadLeavesNormalOrFastWithoutSurplus_ThenItKeepsItsMinimumForTheStopDelay(FlexibleLoadMode mode)
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Mode = mode });
        scenario.Run(0m);
        scenario.RunFor(TimeSpan.FromMinutes(20), 0m);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Optimize });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);
        var afterSwitch = scenario.Decision;
        var switchedToOptimizeAt = scenario.Now;
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 0m);
        var beforeEnd = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), afterSwitch.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.StoppingSoon, switchedToOptimizeAt + TimeSpan.FromMinutes(5)), afterSwitch.Reason);
        Assert.Equal(LoadSetpoint.OfPower(4140m), beforeEnd.Setpoint);
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenALoadWasSwitchedToNormalRecently_ThenItsMinimumOnTimeCountsFromThere()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Mode = FlexibleLoadMode.Normal });
        scenario.Run(0m);
        var switchedOnAt = scenario.Decision.State.SwitchedAt;
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Optimize });

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(1), 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.KeptRunning, switchedOnAt + TimeSpan.FromMinutes(10)), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenARunningLoadIsSwitchedToFast_ThenOnlyItsPowerChanges()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));
        var switchedOnAt = scenario.Decision.State.SwitchedAt;
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Fast });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(11040m), scenario.Decision.Setpoint);
        Assert.Equal(switchedOnAt, scenario.Decision.State.SwitchedAt);
        Assert.Equal(scenario.Now, scenario.Decision.State.ChangedAt);
    }

    [Fact]
    public void WhenALoadLeavesOffWithSurplus_ThenTheStartDelayBeginsThere()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Mode = FlexibleLoadMode.Off });
        scenario.Run(5000m);
        scenario.RunFor(TimeSpan.FromMinutes(20), 5000m);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Optimize });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, scenario.Now + TimeSpan.FromMinutes(5)), scenario.Decision.Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheLoadIsNotReadyOrHasNoModel_ThenItIsOffAndItsTimersRestart(bool isReady)
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(1));
        scenario.Change(load => load with { IsReady = isReady, PowerModel = isReady ? null : load.PowerModel });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);
        var notReady = scenario.Decision;
        scenario.Change(load => load with { IsReady = true, PowerModel = AllocationScenario.ThreePhaseModel });
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);
        var readyAgain = scenario.Decision;
        var readyAgainAt = scenario.Now;
        scenario.RunFor(TimeSpan.FromMinutes(5), 5000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, notReady.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.NotReady), notReady.Reason);
        Assert.Equal(new LoadState(), notReady.State);
        Assert.Equal(LoadSetpoint.Off, readyAgain.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, readyAgainAt + TimeSpan.FromMinutes(5)), readyAgain.Reason);
        Assert.Equal(readyAgainAt, readyAgain.State.ReadySince);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario.Decision.Setpoint);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal)]
    [InlineData(FlexibleLoadMode.Fast)]
    public void WhenANotReadyLoadIsInNormalOrFast_ThenItIsOff(FlexibleLoadMode mode)
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Mode = mode, IsReady = false });

        // Act
        scenario.Run(5000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(LoadReasonKind.NotReady, scenario.Decision.Reason.Kind);
    }

    [Theory]
    [InlineData(false, 0, LoadReasonKind.StartingSoon)]
    [InlineData(true, 4830, LoadReasonKind.OnSurplus)]
    public void WhenTheCallerStartsWhileALoadRuns_ThenItOnlyRunsOnWithTheSetpointNormal(
        bool wasNormal, int expectedPower, LoadReasonKind expectedReason)
    {
        // Arrange
        var state = new LoadState { Setpoint = wasNormal ? LoadSetpoint.Normal : LoadSetpoint.Off };
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Power = 4830m, State = state });

        // Act
        scenario.Run(5000m);

        // Assert
        Assert.Equal(expectedPower, scenario.Decision.Setpoint.Power);
        Assert.Equal(expectedReason, scenario.Decision.Reason.Kind);
    }

    [Fact]
    public void WhenALoadRunsAtFullPower_ThenItDoesNotUseUpTheSurplus()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("Fast") with { Mode = FlexibleLoadMode.Fast },
            AllocationScenario.CreateLoad("Optimized"));
        scenario.Run(5000m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(5), 5000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(11040m), scenario["Fast"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario["Optimized"].Setpoint);
    }

    [Fact]
    public void WhenAnUncoveredLoadKeepsItsMinimum_ThenItTakesTheSurplusFromTheNextLoad()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("Kept") with { Options = new LoadOptions { ChangeThreshold = 690m, WhenNoSurplus = WhenNoSurplus.Minimum } },
            AllocationScenario.CreateLoad("Waiting") with { PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) });
        scenario.Run(4000m);

        // Act
        scenario.RunFor(TimeSpan.FromHours(1), 4000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["Kept"].Setpoint);
        Assert.Equal(LoadSetpoint.Off, scenario["Waiting"].Setpoint);
        Assert.Equal(LoadReasonKind.WaitingForSurplus, scenario["Waiting"].Reason.Kind);
    }

    [Fact]
    public void WhenIdsRepeat_ThenThrows()
    {
        // Arrange
        ImmutableArray<LoadInput> loads = [AllocationScenario.CreateLoad("A"), AllocationScenario.CreateLoad("B"), AllocationScenario.CreateLoad("A")];
        var surplus = new SurplusResult(0m, BatteryRule.NoBattery);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => Allocator.Allocate(DateTimeOffset.UnixEpoch, surplus, loads, []));
    }

    [Fact]
    public void WhenLoadsOrCircuitsAreDefault_ThenTheyCountAsEmpty()
    {
        // Arrange
        var surplus = new SurplusResult(5000m, BatteryRule.NoBattery);

        // Act
        var withoutLoads = Allocator.Allocate(AllocationScenario.StartTime, surplus, default, []);
        var withoutCircuits = Allocator.Allocate(AllocationScenario.StartTime, surplus, [AllocationScenario.CreateLoad()], default);

        // Assert
        Assert.Empty(withoutLoads);
        Assert.Equal(LoadReasonKind.StartingSoon, Assert.Single(withoutCircuits).Reason.Kind);
    }

    [Fact]
    public void WhenTheChangeThresholdIsNotAboveZero_ThenThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new LoadOptions { ChangeThreshold = 0m });
    }
}
