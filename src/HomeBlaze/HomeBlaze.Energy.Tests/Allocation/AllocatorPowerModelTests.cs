using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

public class AllocatorPowerModelTests
{
    [Theory]
    [InlineData(10400, 10350, 20000, 11000)]
    [InlineData(20000, 11000, 10400, 10350)]
    public void WhenTheMaximumIsLessThanTheThresholdAway_ThenThePowerStillChangesAfterTheInterval(
        int firstSurplus, int firstPower, int secondSurplus, int secondPower)
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { PowerModel = new ContinuousPowerModel(4140m, 11000m, 690m, 3) });
        scenario.Run(firstSurplus);
        scenario.RunFor(TimeSpan.FromMinutes(5), firstSurplus);
        var started = scenario.Decision;

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, secondSurplus);
        var withinInterval = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, secondSurplus);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(firstPower), started.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(firstPower), withinInterval.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(secondPower), scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenALoadWithWideStepsRuns_ThenItFollowsThemAndStopsFromTheLowest()
    {
        // Arrange
        var scenario = new AllocationScenario(AllocationScenario.CreateLoad() with
        {
            PowerModel = new ContinuousPowerModel(1000m, 3000m, 1000m, 3),
            Options = new LoadOptions { ChangeThreshold = 1000m }
        });

        // Act
        scenario.Run(2500m);
        scenario.RunFor(TimeSpan.FromMinutes(5), 2500m);
        var started = scenario.Decision;
        scenario.RunFor(TimeSpan.FromMinutes(20), 3500m);
        var raised = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 2999m);
        var lowered = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 999m);
        var uncovered = scenario.Decision;
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 999m);
        var stopping = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 999m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(2000m), started.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(3000m), raised.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(2000m), lowered.Setpoint);
        Assert.Equal(LoadSetpoint.OfPower(1000m), uncovered.Setpoint);
        Assert.Equal(LoadReasonKind.StoppingSoon, uncovered.Reason.Kind);
        Assert.Equal(LoadSetpoint.OfPower(1000m), stopping.Setpoint);
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
    }

    [Fact]
    public void WhenSurplusIsGoneForALoadWithOnePower_ThenItStaysAtItUntilTheStopDelayEnds()
    {
        // Arrange
        var scenario = new AllocationScenario(
            AllocationScenario.CreateLoad() with { PowerModel = new ContinuousPowerModel(2000m, 2000m, 1m, 1) });
        scenario.StartAndRunFor(TimeSpan.FromMinutes(20));

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 1999m);
        scenario.RunFor(TimeSpan.FromMinutes(4.5), 1999m);
        var stopping = scenario.Decision;
        scenario.RunFor(AllocationScenario.ControlInterval, 1999m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(2000m), stopping.Setpoint);
        Assert.Equal(LoadReasonKind.StoppingSoon, stopping.Reason.Kind);
        Assert.Equal(LoadSetpoint.Off, scenario.Decision.Setpoint);
    }
}
