using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

public class AllocatorTimingTests
{
    private static readonly LoadOptions KeepsMinimum = new() { ChangeThreshold = 690m, WhenNoSurplus = WhenNoSurplus.Minimum };

    [Fact]
    public void WhenSurplusCoversTheMinimumForFiveMinutes_ThenTheLoadStarts()
    {
        // Arrange
        var scenario = new AllocationScenario();
        var surplusAt = scenario.Now;

        // Act
        scenario.Run(5000m);
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 5000m);
        var waiting = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, waiting.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, surplusAt + TimeSpan.FromMinutes(5)), waiting.Reason);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
        Assert.Equal(scenario.Now, scenario.Decision.State.SwitchedAt);
        Assert.Null(scenario.Decision.State.SurplusSince);
    }

    [Fact]
    public void WhenSurplusDropsDuringTheStartDelay_ThenTheDelayStartsAgain()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.Run(5000m);
        scenario.RunFor(TimeSpan.FromMinutes(4), 5000m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 3000m);
        var interrupted = scenario.Decision;
        scenario.RunFor(TimeSpan.FromMinutes(5), 5000m);
        var waiting = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingForSurplus), interrupted.Reason);
        Assert.Equal(LoadSetpoint.Off, waiting.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenSurplusIsBelowTheMinimum_ThenTheLoadWaits()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.Run(4139m);

        // Act
        scenario.RunFor(TimeSpan.FromHours(1), 4139m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingForSurplus), scenario.Decision.Reason);
    }

    [Theory]
    [InlineData(7000, 6900)]
    [InlineData(4140, 4140)]
    [InlineData(20000, 11040)]
    public void WhenSurplusGrows_ThenThePowerFollowsInWholeSteps(int surplus, int expectedPower)
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(1));

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, surplus);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(expectedPower), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
        Assert.Equal(scenario.Now, scenario.Decision.State.ChangedAt);
    }

    [Fact]
    public void WhenTheChangeIsSmallerThanTheThreshold_ThenThePowerStays()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { Options = new LoadOptions { ChangeThreshold = 1380m } });
        scenario.Run(7000m);
        scenario.RunFor(TimeSpan.FromMinutes(5), 7000m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(5), 6700m);
        var small = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 5600m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(6900m), small.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenChangesComeFasterThanTheInterval_ThenThePowerStaysForAMinute()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(1));
        scenario.RunFor(AllocationScenario.ControlInterval, 7000m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 9000m);
        var withinInterval = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(6900m), withinInterval.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(8970m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenSurplusIsGone_ThenTheLoadStopsAfterTheStopDelay()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));
        scenario.Advance(AllocationScenario.ControlInterval);
        var goneAt = scenario.Now;

        // Act
        scenario.Run(0m);
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 0m);
        var stopping = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), stopping.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.StoppingSoon, goneAt + TimeSpan.FromMinutes(5)), stopping.Reason);
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingForSurplus), scenario.Decision.Reason);
        Assert.Equal(scenario.Now, scenario.Decision.State.SwitchedAt);
        Assert.Null(scenario.Decision.State.DeficitSince);
    }

    [Fact]
    public void WhenSurplusReturnsDuringTheStopDelay_ThenTheDelayStartsAgain()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));
        scenario.RunFor(TimeSpan.FromMinutes(4), 0m);
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(5), 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
        Assert.Equal(LoadReasonKind.StoppingSoon, scenario.Decision.Reason.Kind);
    }

    [Fact]
    public void WhenSurplusIsGoneRightAfterAChange_ThenTheLoadIsReducedToItsMinimumAtOnce()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(1));
        scenario.RunFor(AllocationScenario.ControlInterval, 7000m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheLoadJustStarted_ThenItRunsForItsMinimumOnTime()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.Zero);
        var startedAt = scenario.Now;

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(9.5), 0m);
        var kept = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), kept.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.KeptRunning, startedAt + TimeSpan.FromMinutes(10)), kept.Reason);
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheLoadJustStopped_ThenItWaitsForItsMinimumOffTime()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));
        scenario.RunFor(TimeSpan.FromMinutes(5.5), 0m);
        var stoppedAt = scenario.Now;

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(9.5), 5000m);
        var waiting = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);

        // Assert
        Assert.Equal(stoppedAt, waiting.State.SwitchedAt);
        Assert.Equal(LoadSetpoint.Off, waiting.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingAfterStop, stoppedAt + TimeSpan.FromMinutes(10)), waiting.Reason);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheStartDelayEndsAfterTheMinimumOffTime_ThenItIsTheReason()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));
        scenario.RunFor(TimeSpan.FromMinutes(5.5), 0m);
        scenario.RunFor(TimeSpan.FromMinutes(8), 0m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 5000m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, scenario.Now + TimeSpan.FromMinutes(5)), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenNoSurplusKeepsTheMinimum_ThenTheLoadNeverStops()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Options = KeepsMinimum });
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));

        // Act
        scenario.RunFor(TimeSpan.FromHours(1), 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.KeptAtMinimum), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenNoSurplusKeepsTheMinimum_ThenTheLoadStartsAtItAtOnce()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Options = KeepsMinimum });

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.KeptAtMinimum), scenario.Decision.Reason);
        Assert.Equal(scenario.Now, scenario.Decision.State.SwitchedAt);
    }

    [Fact]
    public void WhenNoSurplusKeepsTheMinimumAfterAStop_ThenTheLoadStartsAfterItsMinimumOffTime()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with { Options = KeepsMinimum });
        scenario.Run(0m);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Off });
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);
        var stoppedAt = scenario.Now;
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Optimize });

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(9.5), 0m);
        var waiting = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, waiting.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingAfterStop, stoppedAt + TimeSpan.FromMinutes(10)), waiting.Reason);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheAllowanceCoversTheGap_ThenARunningLoadContinues()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { Allowance = 1000m });
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));

        // Act
        scenario.RunFor(TimeSpan.FromHours(1), 3500m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnGridAllowance), scenario.Decision.Reason);
    }

    [Theory]
    [InlineData(1000, "NoBattery", LoadReasonKind.OnGridAllowance)]
    [InlineData(0, "KeepsLoadsRunning", LoadReasonKind.OnBattery)]
    public void WhenOnlyTheAllowanceOrTheBatteryCoversTheGap_ThenTheLoadIsReducedToItsMinimumAtOnce(
        int allowance, string ruleName, LoadReasonKind expectedReason)
    {
        // Arrange
        var rule = Enum.Parse<BatteryRule>(ruleName);
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with
        {
            Options = new LoadOptions { ChangeThreshold = 1380m },
            Allowance = allowance
        });
        scenario.StartAndRunFor(TimeSpan.Zero);
        var started = scenario.Decision;

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 3500m, rule);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4830m), started.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(expectedReason), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenOnlyTheAllowanceCoversTheGap_ThenAWaitingLoadDoesNotStart()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { Allowance = 1000m });
        scenario.Run(3500m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(5), 3500m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
        Assert.Equal(LoadReasonKind.WaitingForSurplus, scenario.Decision.Reason.Kind);
    }

    [Fact]
    public void WhenTheBatteryKeepsLoadsRunning_ThenARunningLoadContinuesButNoneStarts()
    {
        // Arrange
        var running = new AllocationScenario();
        running.StartAndRunFor(TimeSpan.FromMinutes(20));
        var waiting = new AllocationScenario();

        // Act
        running.RunFor(TimeSpan.FromHours(1), 0m, BatteryRule.KeepsLoadsRunning);
        waiting.RunFor(TimeSpan.FromHours(1), 0m, BatteryRule.KeepsLoadsRunning);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), running.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnBattery), running.Decision.Reason);
        Assert.Equal(LoadSetpoint.Off, waiting.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingForSurplus), waiting.Decision.Reason);
    }

    [Fact]
    public void WhenTheBatteryStartsLoads_ThenAWaitingLoadStartsAfterTheDelay()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.Run(0m, BatteryRule.StartsLoads);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 0m, BatteryRule.StartsLoads);
        var waiting = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 0m, BatteryRule.StartsLoads);
        var started = scenario.Decision;
        scenario.RunFor(TimeSpan.FromHours(1), 0m, BatteryRule.StartsLoads);

        // Assert
        Assert.Equal(LoadReasonKind.StartingSoon, waiting.Reason.Kind);
        Assert.Equal(LoadSetpoint.OfPower(4140m), started.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnBattery), started.Reason);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
    }

    [Theory]
    [InlineData(5000, "StartsLoads", LoadReasonKind.OnSurplus)]
    [InlineData(3500, "KeepsLoadsRunning", LoadReasonKind.OnBattery)]
    [InlineData(3500, "SharesWithLoads", LoadReasonKind.OnGridAllowance)]
    public void WhenSeveralSourcesCoverTheMinimum_ThenTheReasonNamesSurplusThenBatteryThenAllowance(
        int surplus, string ruleName, LoadReasonKind expectedReason)
    {
        // Arrange
        var rule = Enum.Parse<BatteryRule>(ruleName);
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { Allowance = 1000m });
        scenario.StartAndRunFor(TimeSpan.FromMinutes(1));

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, surplus, rule);

        // Assert
        Assert.Equal(new LoadReason(expectedReason), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenThePhasesChangeWhileRunning_ThenTheNewMinimumApplies()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.Zero);
        scenario.Change(load => load with { PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 2000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(1840m), scenario.Decision.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario.Decision.Reason);
    }

    [Fact]
    public void WhenTheMinimumRisesAboveThePower_ThenTheNewMinimumAppliesAtOnce()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) });
        scenario.Run(4200m);
        scenario.RunFor(TimeSpan.FromMinutes(5), 4200m);
        scenario.Change(load => load with { PowerModel = AllocationScenario.ThreePhaseModel });

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 4200m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenATimerLiesInTheFuture_ThenItStartsAgain()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.Run(5000m);
        scenario.RunFor(TimeSpan.FromMinutes(4), 5000m);
        scenario.SetClockBack(TimeSpan.FromHours(2));

        // Act
        scenario.Run(5000m);
        var restarted = scenario.Decision;
        var restartedAt = scenario.Now;
        scenario.RunFor(TimeSpan.FromMinutes(5), 5000m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, restartedAt + TimeSpan.FromMinutes(5)), restarted.Reason);
        Assert.Equal(restartedAt, restarted.State.ReadySince);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheClockIsSetBackWhileRunning_ThenMinimumOnTimeAndStopDelayStartAgain()
    {
        // Arrange
        var scenario = new AllocationScenario();
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));
        scenario.RunFor(TimeSpan.FromMinutes(4), 0m);
        scenario.SetClockBack(TimeSpan.FromHours(2));

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.KeptRunning, scenario.Now + TimeSpan.FromMinutes(10)), scenario.Decision.Reason);
        Assert.Equal(scenario.Now, scenario.Decision.State.DeficitSince);
        Assert.Equal(scenario.Now, scenario.Decision.State.ChangedAt);
    }

    [Fact]
    public void WhenALoadWithOnePowerStarts_ThenItGetsThisPower()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { PowerModel = new ContinuousPowerModel(2000m, 2000m, 1m, 1) });
        scenario.Run(5000m);

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(5), 5000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(2000m), scenario.Decision.Setpoint);
    }
}
