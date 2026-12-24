using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

/// <summary>
/// While a load settles after a command, the surplus is uncertain.
/// </summary>
public class AllocatorSettlingTests
{
    private const string Settling = "Settling";
    private const string Other = "Other";

    private static readonly TimeSpan LongAgo = TimeSpan.FromMinutes(30);

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    [InlineData(25000)]
    public void WhenALoadSettles_ThenEveryRunningLoadKeepsItsPower(int surplus)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateSettling(6900m), AllocationScenario.CreateRunningLoad(Other, 8280m, LongAgo));

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(2), surplus);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(6900m), LoadSetpoint.OfPower(8280m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal(AllocationScenario.StartTime - LongAgo, scenario[Other].State.ChangedAt);
    }

    [Fact]
    public void WhenTheLoadHasSettled_ThenTheSurplusDecidesAgain()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateSettling(6900m));
        scenario.Run(9000m);

        // Act
        scenario.Change(load => load with { SettlingUntil = null }, Settling);
        scenario.Run(9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(8970m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheEndOfTheSettlingIsReached_ThenTheSurplusDecidesAgain()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateSettling(6900m) with { SettlingUntil = AllocationScenario.StartTime });

        // Act
        scenario.Run(9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(8970m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenALoadSettlesDuringTheStartDelayOfAnother_ThenTheDelayStandsStill()
    {
        // Arrange: the surplus covers both.
        var scenario = new AllocationScenario(AllocationScenario.CreateRunningLoad(Settling, 4140m, LongAgo), AllocationScenario.CreateLoad(Other));
        scenario.Run(9000m);
        scenario.RunFor(TimeSpan.FromMinutes(1), 9000m);

        // Act: no surplus meanwhile, which can be a wrong one.
        SetSettling(scenario, isSettling: true);
        scenario.RunFor(TimeSpan.FromMinutes(2), 0m);
        var held = scenario[Other];
        SetSettling(scenario, isSettling: false);
        scenario.RunFor(TimeSpan.FromMinutes(3.5), 9000m);
        var before = scenario[Other];
        scenario.RunFor(TimeSpan.FromSeconds(30), 9000m);

        // Assert
        Assert.Equal(LoadReasonKind.StartingSoon, held.Reason.Kind);
        Assert.Equal(LoadSetpoint.Off, before.Setpoint);
        Assert.Equal(AllocationScenario.StartTime + TimeSpan.FromMinutes(7), before.Reason.Until);
        Assert.Equal(LoadSetpointKind.Power, scenario[Other].Setpoint.Kind);
    }

    [Fact]
    public void WhenALoadSettlesDuringItsStopDelay_ThenTheDelayStandsStill()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateRunningLoad(Settling, 4140m, LongAgo));
        scenario.Run(0m);

        // Act: enough surplus meanwhile, which can be a wrong one.
        SetSettling(scenario, isSettling: true);
        scenario.RunFor(TimeSpan.FromMinutes(2), 9000m);
        var held = scenario.Decision;
        SetSettling(scenario, isSettling: false);
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 0m);
        var before = scenario.Decision;
        scenario.RunFor(TimeSpan.FromSeconds(30), 0m);

        // Assert
        Assert.Equal(LoadReasonKind.StoppingSoon, held.Reason.Kind);
        Assert.Equal(LoadSetpoint.OfPower(4140m), before.Setpoint);
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheMinimumOffTimeEndsWhileALoadSettles_ThenTheOtherStartsOnlyAfterwards()
    {
        // Arrange: off for 9 min, and there has been enough surplus for long.
        var scenario = new AllocationScenario(CreateSettling(4140m), CreateWaiting(offFor: TimeSpan.FromMinutes(9), surplusFor: TimeSpan.FromMinutes(6)));

        // Act
        scenario.Run(9000m);
        var waiting = scenario[Other];
        scenario.RunFor(TimeSpan.FromMinutes(2), 9000m);
        var held = scenario[Other];
        SetSettling(scenario, isSettling: false);
        scenario.Run(9000m);

        // Assert: the minimum off time runs on.
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingAfterStop, AllocationScenario.StartTime + TimeSpan.FromMinutes(1)), waiting.Reason);
        Assert.Equal(LoadSetpoint.Off, held.Setpoint);
        Assert.Equal(LoadReasonKind.StartingSoon, held.Reason.Kind);
        Assert.Equal(LoadSetpointKind.Power, scenario[Other].Setpoint.Kind);
    }

    [Theory]
    [InlineData(12, 4140)]
    [InlineData(5, 0)]
    public void WhenTheCircuitHasNoRoomAnymore_ThenASettlingLoadGivesWayAtOnce(int current, int expectedPower)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateSettling(11040m) with { Circuit = "Cable" })
        {
            Circuits = [new CircuitInput("Cable", null, null, current, IsEnforcedByDevices: false, UnmanagedPower: 0m)]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        Assert.Equal(expectedPower, scenario.Decision.Setpoint.Power);
    }

    [Fact]
    public void WhenAnotherLoadGetsFullPower_ThenItDoesNotWait()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateSettling(4140m), AllocationScenario.CreateLoad(Other) with { Mode = FlexibleLoadMode.Fast });

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal([4140m, 11040m], scenario.Decisions.Select(decision => decision.Setpoint.Power));
    }

    [Fact]
    public void WhenALoadComesFromNormal_ThenItGetsItsMinimumAtOnce()
    {
        // Arrange
        var fromNormal = AllocationScenario.CreateLoad(Other) with { State = new LoadState { Setpoint = LoadSetpoint.Normal } };
        var scenario = new AllocationScenario(CreateSettling(6900m), fromNormal);

        // Act
        scenario.Run(20000m);

        // Assert
        Assert.Equal([6900m, 4140m], scenario.Decisions.Select(decision => decision.Setpoint.Power));
    }

    [Fact]
    public void WhenTheMaximumOfASettlingLoadGetsLower_ThenItGetsTheNewMaximum()
    {
        // Arrange: such as a car that turns out to charge on one phase.
        var scenario = new AllocationScenario(CreateSettling(6900m) with { PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) });

        // Act
        scenario.Run(20000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(3680m), scenario.Decision.Setpoint);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Off, true)]
    [InlineData(FlexibleLoadMode.Fast, true)]
    [InlineData(FlexibleLoadMode.Optimize, false)]
    public void WhenTheSettlingLoadDoesNotFollowTheSurplus_ThenItDoesNotHoldTheOthers(FlexibleLoadMode mode, bool isReady)
    {
        // Arrange: the surplus does not depend on what it draws.
        var scenario = new AllocationScenario(
            CreateSettling(4140m) with { Mode = mode, IsReady = isReady }, AllocationScenario.CreateRunningLoad(Other, 4140m, LongAgo));

        // Act
        scenario.Run(7000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(6900m), scenario[Other].Setpoint);
    }

    private static LoadInput CreateSettling(decimal power) => AllocationScenario.CreateRunningLoad(Settling, power, TimeSpan.FromMinutes(1)) with
    {
        SettlingUntil = AllocationScenario.StartTime + TimeSpan.FromHours(1)
    };

    private static LoadInput CreateWaiting(TimeSpan offFor, TimeSpan surplusFor) => AllocationScenario.CreateLoad(Other) with
    {
        State = new LoadState
        {
            ReadySince = AllocationScenario.StartTime - LongAgo,
            SwitchedAt = AllocationScenario.StartTime - offFor,
            SurplusSince = AllocationScenario.StartTime - surplusFor
        }
    };

    private static void SetSettling(AllocationScenario scenario, bool isSettling) =>
        scenario.Change(load => load with { SettlingUntil = isSettling ? scenario.Now + TimeSpan.FromHours(1) : null }, Settling);
}
