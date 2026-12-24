using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation.Circuits;

/// <summary>
/// How loads that do not follow the surplus are limited by their circuits, and what they leave for the others.
/// </summary>
public class AllocatorCircuitModeTests
{
    private static readonly TimeSpan MinimumOffTime = TimeSpan.FromMinutes(10);

    [Theory]
    [InlineData(FlexibleLoadMode.Fast, true)]
    [InlineData(FlexibleLoadMode.Fast, false)]
    [InlineData(FlexibleLoadMode.Normal, true)]
    [InlineData(FlexibleLoadMode.Normal, false)]
    public void WhenALoadAtFixedPowerFillsTheCircuit_ThenTheOtherWaitsWhateverItsPriority(FlexibleLoadMode mode, bool isEnforced)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateLoad("A", mode) with { Priority = 2 }, CreateLoad("B", FlexibleLoadMode.Optimize))
        {
            Circuits = [CreateCircuit(current: 16m, isEnforced: isEnforced)]
        };

        // Act
        scenario.Run(20000m);
        scenario.RunFor(TimeSpan.FromMinutes(10), 20000m);

        // Assert
        Assert.Equal(mode == FlexibleLoadMode.Normal ? LoadSetpoint.Normal : LoadSetpoint.OfPower(11040m), scenario["A"].Setpoint);
        Assert.Equal(mode == FlexibleLoadMode.Normal ? LoadReasonKind.Normal : LoadReasonKind.Fast, scenario["A"].Reason.Kind);
        Assert.Equal(LoadSetpoint.Off, scenario["B"].Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), scenario["B"].Reason);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Fast, false)]
    [InlineData(FlexibleLoadMode.Normal, false)]
    [InlineData(FlexibleLoadMode.Optimize, true)]
    public void WhenTwoLoadsAtFixedPowerShareACircuit_ThenTheySplitItEvenly(FlexibleLoadMode mode, bool requestsFastPower)
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateLoad("A", mode) with { RequestsFastPower = requestsFastPower }, CreateLoad("B", mode) with { RequestsFastPower = requestsFastPower })
        {
            Circuits = [CreateCircuit(current: 16m)]
        };

        // Act
        scenario.Run(0m);

        // Assert
        Assert.All(scenario.Decisions, decision => Assert.Equal(LoadSetpoint.OfPower(5520m), decision.Setpoint));
        Assert.All(scenario.Decisions, decision => Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), decision.Reason));
    }

    [Fact]
    public void WhenTheDevicesKeepTheLimit_ThenLoadsAtFixedPowerAreNotLimited()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateLoad("A", FlexibleLoadMode.Normal), CreateLoad("B", FlexibleLoadMode.Fast))
        {
            Circuits = [CreateCircuit(current: 16m, isEnforced: true)]
        };

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal([LoadSetpoint.Normal, LoadSetpoint.OfPower(11040m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal([LoadReasonKind.Normal, LoadReasonKind.Fast], scenario.Decisions.Select(decision => decision.Reason.Kind));
    }

    [Theory]
    [InlineData(true, false, 9660)]
    [InlineData(false, true, 5520)]
    public void WhenTheDevicesKeepOnlyOneLimitOfTheTree_ThenTheOtherOneCounts(bool isEnforced, bool isParentEnforced, int expectedPower)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateLoad("A", FlexibleLoadMode.Fast), CreateLoad("B", FlexibleLoadMode.Fast))
        {
            Circuits =
            [
                CreateCircuit(current: 16m, isEnforced: isEnforced) with { Parent = "House" },
                CreateCircuit(power: 20000m, isEnforced: isParentEnforced) with { Name = "House" }
            ]
        };

        // Act
        scenario.Run(0m);

        // Assert
        Assert.All(scenario.Decisions, decision => Assert.Equal(LoadSetpoint.OfPower(expectedPower), decision.Setpoint));
    }

    [Fact]
    public void WhenLoadsAtFixedPowerHaveDifferentPriorities_ThenTheFirstGetsAllItCanDraw()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateLoad("A", FlexibleLoadMode.Fast) with { Priority = 2 }, CreateLoad("B", FlexibleLoadMode.Fast))
        {
            Circuits = [CreateCircuit(current: 20m)]
        };

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal([LoadSetpoint.Off, LoadSetpoint.OfPower(11040m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal([LoadReasonKind.LimitedByCircuit, LoadReasonKind.Fast], scenario.Decisions.Select(decision => decision.Reason.Kind));
    }

    [Fact]
    public void WhenNotAllMinimumsOfAGroupFit_ThenTheRunningLoadStaysOn()
    {
        // Arrange
        var running = AllocationScenario.CreateRunningLoad("B", 11040m, TimeSpan.FromMinutes(10));
        var scenario = new AllocationScenario(
            CreateLoad("A", FlexibleLoadMode.Fast), running with { Mode = FlexibleLoadMode.Fast, Circuit = "Wallboxes" })
        {
            Circuits = [CreateCircuit(power: 6000m)]
        };

        // Act
        scenario.Run(0m);

        // Assert
        Assert.Equal([LoadSetpoint.Off, LoadSetpoint.OfPower(5520m)], scenario.Decisions.Select(decision => decision.Setpoint));
    }

    [Fact]
    public void WhenALoadAtFixedPowerIsOnePhase_ThenItsCurrentCounts()
    {
        // Arrange
        var scenario = new AllocationScenario(
            CreateLoad("A", FlexibleLoadMode.Fast) with { PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) },
            CreateLoad("B", FlexibleLoadMode.Optimize) with { State = AllocationScenario.CreateRunningLoad("B", 4140m, TimeSpan.FromMinutes(10)).State })
        {
            Circuits = [CreateCircuit(current: 24m)]
        };

        // Act
        scenario.Run(20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(3680m), LoadSetpoint.OfPower(5520m)], scenario.Decisions.Select(decision => decision.Setpoint));
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal)]
    [InlineData(FlexibleLoadMode.Fast)]
    public void WhenTheCircuitStoppedALoadAtFixedPower_ThenItStaysOffForItsMinimumOffTime(FlexibleLoadMode mode)
    {
        // Arrange
        var scenario = new AllocationScenario(CreateLoad("A", mode)) { Circuits = [CreateCircuit(power: 12000m)] };
        scenario.Run(0m);
        scenario.Circuits = [CreateCircuit(power: 4000m)];
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);
        var stopped = scenario.Decision;
        var stoppedAt = scenario.Now;
        scenario.Circuits = [CreateCircuit(power: 12000m)];

        // Act
        scenario.RunFor(MinimumOffTime - AllocationScenario.ControlInterval, 0m);
        var beforeEnd = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, stopped.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), stopped.Reason);
        Assert.Equal(LoadSetpoint.Off, beforeEnd.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingAfterStop, stoppedAt + MinimumOffTime), beforeEnd.Reason);
        Assert.NotEqual(LoadSetpoint.Off, scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheCircuitNeverLetALoadRun_ThenItStartsWithTheRoom()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateLoad("A", FlexibleLoadMode.Fast)) { Circuits = [CreateCircuit(power: 4000m)] };
        scenario.Run(0m);
        scenario.Circuits = [CreateCircuit(power: 12000m)];

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(11040m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenTheUserSwitchesALoadOffAndOnAfterTheCircuitStoppedIt_ThenItStartsAtOnce()
    {
        // Arrange
        var scenario = new AllocationScenario(CreateLoad("A", FlexibleLoadMode.Fast)) { Circuits = [CreateCircuit(power: 12000m)] };
        scenario.Run(0m);
        scenario.Circuits = [CreateCircuit(power: 4000m)];
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);
        scenario.Circuits = [CreateCircuit(power: 12000m)];
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Off }, "A");
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Fast }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(11040m), scenario.Decision.Setpoint);
    }

    private static CircuitInput CreateCircuit(decimal? power = null, decimal? current = null, bool isEnforced = false) =>
        new("Wallboxes", Parent: null, power, current, isEnforced, UnmanagedPower: 0m);

    private static LoadInput CreateLoad(string id, FlexibleLoadMode mode) => AllocationScenario.CreateLoad(id) with { Mode = mode, Circuit = "Wallboxes" };
}
