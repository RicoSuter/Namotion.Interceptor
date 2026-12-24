using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation;

public class LoadInputTests
{
    [Theory]
    [InlineData(FlexibleLoadMode.Optimize, true, true, false, true)]
    [InlineData(FlexibleLoadMode.Optimize, true, true, true, false)]
    [InlineData(FlexibleLoadMode.Optimize, false, true, false, false)]
    [InlineData(FlexibleLoadMode.Optimize, true, false, false, false)]
    [InlineData(FlexibleLoadMode.Off, true, true, false, false)]
    [InlineData(FlexibleLoadMode.Normal, true, true, false, false)]
    [InlineData(FlexibleLoadMode.Fast, true, true, false, false)]
    public void WhenALoadIsOptimizedAndReadyWithoutFastPower_ThenOnlyThenItFollowsTheSurplus(
        FlexibleLoadMode mode, bool isReady, bool hasModel, bool requestsFastPower, bool expected)
    {
        // Act
        var load = AllocationScenario.CreateLoad() with
        {
            Mode = mode,
            IsReady = isReady,
            PowerModel = hasModel ? AllocationScenario.ThreePhaseModel : null,
            RequestsFastPower = requestsFastPower
        };

        // Assert
        Assert.Equal(expected, load.FollowsSurplus);
    }

    [Fact]
    public void WhenTheLastSetpointWasOffOrNormal_ThenTheLoadAlreadyFollowsTheSurplus()
    {
        // Act
        var waiting = AllocationScenario.CreateLoad() with { State = new LoadState { Setpoint = LoadSetpoint.Off } };
        var fromNormal = AllocationScenario.CreateLoad() with { State = new LoadState { Setpoint = LoadSetpoint.Normal } };

        // Assert
        Assert.True(waiting.FollowsSurplus);
        Assert.True(fromNormal.FollowsSurplus);
    }
}
