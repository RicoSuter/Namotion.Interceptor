using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

/// <summary>
/// How loads share the surplus while the change interval or the change threshold keeps some of them at their previous power.
/// </summary>
public class AllocatorSharingTests
{
    private static readonly TimeSpan WithinInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AfterInterval = TimeSpan.FromMinutes(10);

    [Theory]
    [InlineData(8280, 5520)]
    [InlineData(4140, 9660)]
    public void WhenTheIntervalHoldsALoad_ThenTheOtherGetsWhatIsReallyLeft(int heldPower, int expectedPower)
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 4830m, AfterInterval),
            AllocationScenario.CreateRunningLoad("B", heldPower, WithinInterval));

        // Act
        scenario.Run(14000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(expectedPower), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(heldPower), scenario["B"].Setpoint);
    }

    [Theory]
    [InlineData(1380, 13000, 5520)]
    [InlineData(2000, 16560, 9660)]
    public void WhenTheThresholdHoldsTheFirstLoad_ThenTheOtherGetsWhatIsReallyLeft(int threshold, int surplus, int expectedPower)
    {
        // Arrange
        var options = new LoadOptions { ChangeThreshold = threshold };
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 6900m, AfterInterval) with { Options = options },
            AllocationScenario.CreateRunningLoad("B", 6900m, AfterInterval) with { Options = options });

        // Act
        scenario.Run(surplus);
        var first = scenario.Decisions;
        scenario.RunFor(TimeSpan.FromMinutes(10), surplus);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(6900m), LoadSetpoint.OfPower(expectedPower)], first.Select(decision => decision.Setpoint));
        Assert.Equal(first.Select(decision => decision.Setpoint), scenario.Decisions.Select(decision => decision.Setpoint));
    }

    [Fact]
    public void WhenAHeldLoadUsesUpTheRest_ThenTheThresholdDoesNotHoldTheOther()
    {
        // Arrange
        var options = new LoadOptions { ChangeThreshold = 1380m };
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 4830m, AfterInterval) with { Options = options },
            AllocationScenario.CreateRunningLoad("B", 4830m, AfterInterval) with { Options = options });

        // Act
        scenario.Run(2 * 4140m + 100m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenAHeldLoadTakesMoreThanIsLeft_ThenTheNextGroupGoesToItsMinimumAndKeepsRunning()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 11040m, WithinInterval),
            AllocationScenario.CreateRunningLoad("B", 5520m, AfterInterval) with
            {
                Priority = 2,
                Options = new LoadOptions { ChangeThreshold = 2000m }
            });

        // Act
        scenario.Run(9000m);
        var held = scenario.Decisions;
        scenario.RunFor(WithinInterval, 9000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(11040m), LoadSetpoint.OfPower(4140m)], held.Select(decision => decision.Setpoint));
        Assert.All(held, decision => Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), decision.Reason));
        Assert.Equal(LoadSetpoint.OfPower(4830m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheIntervalHoldsALowerPriority_ThenTheHigherOneGetsWhatIsReallyLeft()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 4140m, AfterInterval),
            AllocationScenario.CreateRunningLoad("B", 8280m, WithinInterval) with { Priority = 2 });

        // Act
        scenario.Run(14000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(5520m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(8280m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheIntervalOfALowerPriorityEnds_ThenTheHigherOneGetsItsPowerInThatCycle()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 4140m, AfterInterval),
            AllocationScenario.CreateRunningLoad("B", 8280m, WithinInterval) with { Priority = 2 });

        // Act
        scenario.Run(12900m);
        var held = scenario.Decisions;
        scenario.RunFor(WithinInterval, 12900m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(4140m), LoadSetpoint.OfPower(8280m)], held.Select(decision => decision.Setpoint));
        Assert.Equal(LoadSetpoint.OfPower(8280m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheIntervalHoldsALowerPriorityAboveTheSurplus_ThenTheHigherOneStaysAtItsMinimum()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 5520m, AfterInterval),
            AllocationScenario.CreateRunningLoad("B", 11040m, WithinInterval) with { Priority = 2 });

        // Act
        scenario.Run(9000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(11040m), scenario["B"].Setpoint);
        Assert.All(scenario.Decisions, decision => Assert.Equal(new LoadReason(LoadReasonKind.OnSurplus), decision.Reason));
    }

    [Fact]
    public void WhenTheThresholdHoldsALowerPriority_ThenNothingIsReservedForIt()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 4140m, AfterInterval),
            AllocationScenario.CreateRunningLoad("B", 5520m, AfterInterval) with
            {
                Priority = 2,
                Options = new LoadOptions { ChangeThreshold = 2000m }
            });

        // Act
        scenario.Run(11040m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(6900m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheStepsAreNoFiniteDecimals_ThenTheSharingEnds()
    {
        // Arrange
        var options = new LoadOptions { ChangeThreshold = 100m, StartDelay = TimeSpan.Zero };
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad("A") with { Options = options, PowerModel = new ContinuousPowerModel(3220m, 6220m, 3000m / 13m, 3) },
            AllocationScenario.CreateLoad("B") with { Options = options, PowerModel = new ContinuousPowerModel(460m, 1960m, 1500m / 13m, 1) },
            AllocationScenario.CreateLoad("C") with { Options = options, PowerModel = new ContinuousPowerModel(3220m, 6720m, 3500m / 13m, 3) });

        // Act
        scenario.Run(9900m);

        // Assert
        Assert.InRange(9900m - scenario.Decisions.Sum(decision => decision.Setpoint.Power), 0m, 1500m / 13m);
    }

    [Fact]
    public void WhenAModelRoundsBelowASupportedPower_ThenTheSharingNeverLowersTheLoad()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with
        {
            PowerModel = new ImprecisePowerModel(),
            Options = new LoadOptions { ChangeThreshold = 500m, StartDelay = TimeSpan.Zero }
        });

        // Act
        scenario.Run(2005m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(2000m), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenAnUncoveredLoadTakesTheRest_ThenTheCoveredOneGoesToItsMinimumAfterTheInterval()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateRunningLoad("A", 6900m, WithinInterval),
            AllocationScenario.CreateRunningLoad("B", 6900m, WithinInterval) with { Priority = 2 });

        // Act
        scenario.Run(7000m);
        var held = scenario.Decisions;
        scenario.RunFor(WithinInterval, 7000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(6900m), LoadSetpoint.OfPower(4140m)], held.Select(decision => decision.Setpoint));
        Assert.Equal([LoadReasonKind.OnSurplus, LoadReasonKind.StoppingSoon], held.Select(decision => decision.Reason.Kind));
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["A"].Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["B"].Setpoint);
    }

    [Fact]
    public void WhenTheSurplusHasAnySize_ThenTheGroupUsesAllWholeStepsAndNoMore()
    {
        // Arrange
        var options = new LoadOptions { ChangeThreshold = 690m, StartDelay = TimeSpan.Zero };

        for (var surplus = 3 * 4140m; surplus < 3 * 11040m; surplus += 115m)
        {
            var scenario = new AllocationScenario(
                AllocationScenario.CreateLoad("A") with { Options = options },
                AllocationScenario.CreateLoad("B") with { Options = options },
                AllocationScenario.CreateLoad("C") with { Options = options });

            // Act
            scenario.Run(surplus);

            // Assert
            var powers = scenario.Decisions.Select(decision => decision.Setpoint.Power).ToArray();
            Assert.InRange(surplus - powers.Sum(), 0m, 689m);
            Assert.InRange(powers.Max() - powers.Min(), 0m, 690m);
            Assert.Equal(powers.OrderDescending(), powers);
        }
    }
}
