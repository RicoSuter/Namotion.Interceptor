using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

public class AllocatorPriorityTests
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(5);

    [Fact]
    public void WhenSurplusCoversOneOfTwo_ThenOnlyOneStarts()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad("A"), AllocationScenario.CreateLoad("B"));
        scenario.Run(6000m);
        scenario.RunFor(StartDelay - AllocationScenario.ControlInterval, 6000m);
        var waiting = scenario.Decisions;

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 6000m);

        // Assert
        Assert.All(waiting, decision => Assert.Equal(LoadReasonKind.StartingSoon, decision.Reason.Kind));
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["A"].Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), scenario["A"].Reason);
        Assert.Equal(LoadSetpoint.Off, scenario["B"].Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.WaitingForSurplus), scenario["B"].Reason);
    }

    [Fact]
    public void WhenTheLevelsAreKnown_ThenTheLowerOneStarts()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A") with { FillLevel = 0.6m },
            AllocationScenario.CreateLoad("B") with { FillLevel = 0.3m });

        // Act
        scenario.Run(6000m);
        scenario.RunFor(StartDelay, 6000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["B"].Setpoint);
    }

    [Theory]
    [InlineData("A", "B")]
    [InlineData("B", "A")]
    public void WhenALevelIsUnknown_ThenTheOneReadyLongestStarts(string readyFirst, string readyLater)
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad(readyFirst) with { FillLevel = 0.6m },
            AllocationScenario.CreateLoad(readyLater) with { IsReady = false });
        scenario.Run(0m);
        scenario.RunFor(TimeSpan.FromHours(1), 0m);
        scenario.Change(load => load with { IsReady = true }, readyLater);

        // Act
        scenario.RunFor(StartDelay + AllocationScenario.ControlInterval, 6000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario[readyFirst].Setpoint);
        Assert.Equal(LoadSetpoint.Off, scenario[readyLater].Setpoint);
    }

    [Fact]
    public void WhenOneIsRunning_ThenItKeepsRunningAtTheSamePriority()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A") with { FillLevel = 0.6m },
            AllocationScenario.CreateLoad("B") with { FillLevel = 0.3m, IsReady = false });
        scenario.Run(6000m);
        scenario.RunFor(StartDelay, 6000m);
        var startedAt = scenario.Now;
        scenario.Change(load => load with { IsReady = true }, "B");

        // Act
        scenario.RunFor(TimeSpan.FromHours(1), 6000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["A"].Setpoint);
        Assert.Equal(startedAt, scenario["A"].State.SwitchedAt);
        Assert.Equal(LoadSetpoint.Off, scenario["B"].Setpoint);
        Assert.Null(scenario["B"].State.SwitchedAt);
    }

    [Fact]
    public void WhenTheOtherIsReadyLonger_ThenTheRunningOneStillKeepsRunning()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A"),
            AllocationScenario.CreateRunningLoad("B", 5520m, TimeSpan.FromHours(1)));
        scenario.Change(load => load with { State = load.State with { ReadySince = scenario.Now - TimeSpan.FromHours(2) } }, "A");

        // Act
        scenario.Run(6000m);
        scenario.RunFor(TimeSpan.FromHours(1), 6000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenSurplusCoversOneOfTwoRunning_ThenTheOneReadyLongestKeepsRunningWhateverTheLevels()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 6900m, TimeSpan.FromHours(1)) with { FillLevel = 0.3m },
            AllocationScenario.CreateRunningLoad("B", 6900m, TimeSpan.FromHours(1)) with { FillLevel = 0.6m });
        scenario.Change(load => load with { State = load.State with { ReadySince = scenario.Now - TimeSpan.FromHours(2) } }, "B");

        // Act
        scenario.Run(6000m);
        scenario.RunFor(TimeSpan.FromMinutes(5), 6000m);

        // Assert
        Assert.Equal(LoadSetpoint.Off, scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["B"].Setpoint);
    }

    [Theory]
    [InlineData(14000, 6900, 6900)]
    [InlineData(14600, 7590, 6900)]
    [InlineData(8280, 4140, 4140)]
    [InlineData(30000, 11040, 11040)]
    public void WhenTheGroupHasMoreThanTheMinimums_ThenItSharesEvenly(int surplus, int expectedFirst, int expectedSecond)
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad("A"), AllocationScenario.CreateLoad("B"));

        // Act
        scenario.Run(surplus);
        scenario.RunFor(StartDelay, surplus);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(expectedFirst), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(expectedSecond), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenRoundingLeavesSeveralSteps_ThenEachLoadGetsAtMostOneOfThem()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A"), AllocationScenario.CreateLoad("B"), AllocationScenario.CreateLoad("C"));
        var surplus = 3 * 4140m + 3 * 600m;

        // Act
        scenario.Run(surplus);
        scenario.RunFor(StartDelay, surplus);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario["B"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["C"].Setpoint);
    }

    [Fact]
    public void WhenTheMinimumsAndStepsDiffer_ThenThePowerAboveTheMinimumsIsSharedAndTheSmallerStepTakesTheRest()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A"),
            AllocationScenario.CreateLoad("B") with { PowerModel = new ContinuousPowerModel(1380m, 3680m, 230m, 1) });
        var surplus = 4140m + 1380m + 2 * 920m;

        // Act
        scenario.Run(surplus);
        scenario.RunFor(StartDelay, surplus);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m + 690m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(1380m + 920m + 230m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenOneOfTheGroupIsAtItsMaximum_ThenTheOtherGetsTheRest()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A") with { PowerModel = new ContinuousPowerModel(4140m, 5520m, 690m, 3) },
            AllocationScenario.CreateLoad("B"));

        // Act
        scenario.Run(14000m);
        scenario.RunFor(StartDelay, 14000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(8280m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenPrioritiesDiffer_ThenTheFirstIsFilledFirst()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A") with { Priority = 2 },
            AllocationScenario.CreateLoad("B") with { Priority = 1 });

        // Act
        scenario.Run(14000m);
        scenario.RunFor(StartDelay, 14000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(9660m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheFirstGroupIsFull_ThenTheNextGroupGetsTheRest()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A"),
            AllocationScenario.CreateLoad("B") with { PowerModel = new ContinuousPowerModel(2000m, 2000m, 1m, 1) },
            AllocationScenario.CreateLoad("C") with { Priority = 2 });

        // Act
        scenario.Run(20000m);
        scenario.RunFor(StartDelay, 20000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(11040m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(2000m), scenario["B"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(6900m), scenario["C"].Setpoint);
    }

    [Fact]
    public void WhenAHigherPriorityLoadGetsReady_ThenTheLowerOneStopsAfterItsDelay()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A") with { IsReady = false },
            AllocationScenario.CreateLoad("B") with { Priority = 2 });
        scenario.Run(6000m);
        scenario.RunFor(TimeSpan.FromMinutes(20), 6000m);
        scenario.Change(load => load with { IsReady = true }, "A");
        scenario.RunFor(AllocationScenario.ControlInterval, 6000m);

        // Act
        scenario.RunFor(StartDelay - AllocationScenario.ControlInterval, 6000m);
        var beforeStart = scenario.Decisions;
        scenario.RunFor(AllocationScenario.ControlInterval, 6000m);
        var (startedA, stoppingB, startedAt) = (scenario["A"], scenario["B"], scenario.Now);
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 6000m);
        var beforeStop = scenario["B"];
        scenario.RunFor(AllocationScenario.ControlInterval, 6000m);

        // Assert
        Assert.Equal([LoadSetpoint.Off, LoadSetpoint.OfPower(5520m)], beforeStart.Select(decision => decision.Setpoint));
        Assert.Equal(LoadSetpoint.OfPower(4140m), startedA.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), stoppingB.Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.StoppingSoon, startedAt + TimeSpan.FromMinutes(5)), stoppingB.Reason);
        Assert.Equal(LoadSetpoint.OfPower(4140m), beforeStop.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.Off, scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenALoadWithOnePowerSharesTheGroup_ThenTheContinuousLoadTakesTheRest()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A") with { PowerModel = new ContinuousPowerModel(2000m, 2000m, 1m, 1) },
            AllocationScenario.CreateLoad("B"));

        // Act
        scenario.Run(9000m);
        scenario.RunFor(StartDelay, 9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(2000m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(6900m), scenario["B"].Setpoint);
    }

    [Theory]
    [InlineData("A", "B", "C", "D")]
    [InlineData("D", "C", "B", "A")]
    [InlineData("C", "A", "D", "B")]
    public void WhenTheLoadsArriveInAnotherOrder_ThenEachGetsTheSameDecision(params string[] ids)
    {
        // Arrange
        var loads = new Dictionary<string, LoadInput>
        {
            ["A"] = AllocationScenario.CreateLoad("A") with { FillLevel = 0.5m },
            ["B"] = AllocationScenario.CreateLoad("B") with { FillLevel = 0.5m },
            ["C"] = AllocationScenario.CreateLoad("C") with { FillLevel = 0.2m },
            ["D"] = AllocationScenario.CreateLoad("D") with { Priority = 2 }
        };
        var expected = new AllocationScenario([.. loads.Values]);
        var scenario = new AllocationScenario([.. ids.Select(id => loads[id])]);

        foreach (var surplus in new[] { 6000m, 9000m, 15000m, 23000m, 17500m, 8500m, 0m })
        {
            for (var cycle = 0; cycle < 25; cycle++)
            {
                // Act
                expected.RunFor(AllocationScenario.ControlInterval, surplus);
                scenario.RunFor(AllocationScenario.ControlInterval, surplus);

                // Assert
                Assert.Equal(ids, scenario.Decisions.Select(decision => decision.Id));
                Assert.All(ids, id => Assert.Equal(expected[id], scenario[id]));
            }
        }
    }
}
