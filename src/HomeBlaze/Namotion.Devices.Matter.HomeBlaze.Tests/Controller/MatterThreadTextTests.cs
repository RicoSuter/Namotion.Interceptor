using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.Matter.HomeBlaze.Controller;
using Namotion.Devices.Matter.ThreadNetwork;

namespace Namotion.Devices.Matter.HomeBlaze.Tests.Controller;

public class MatterThreadTextTests
{
    [Theory]
    [InlineData(ThreadBorderRouterState.Leader, "Home", null, "connected")]
    [InlineData(ThreadBorderRouterState.Router, "Home", null, "connected")]
    [InlineData(ThreadBorderRouterState.Child, "Home", null, "connected")]
    [InlineData(ThreadBorderRouterState.Detached, "Home", null, "connecting")]
    [InlineData(ThreadBorderRouterState.Disabled, "Home", "Thread is off.", "off")]
    [InlineData(ThreadBorderRouterState.Disabled, null, null, "no network")]
    [InlineData(null, null, null, "checking")]
    [InlineData(null, null, "It cannot be reached.", "not available")]
    public void WhenStateIsDescribed_ThenItIsInPlainWords(ThreadBorderRouterState? state, string? networkName, string? problem, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, MatterThreadText.GetState(state, networkName, problem));
    }

    [Fact]
    public void WhenTheMatterServerIsNotConnected_ThenTheStateIsUnknown()
    {
        // Arrange
        using var controller = new MatterController(NullLogger<MatterController>.Instance);

        // Act & Assert
        Assert.Equal("unknown", MatterThreadText.GetState(controller));
    }

    [Theory]
    [InlineData(true, ThreadBorderRouterState.Disabled, null, "reachable")]
    [InlineData(true, null, null, "checking")]
    [InlineData(true, null, "It cannot be reached.", "not available")]
    [InlineData(false, ThreadBorderRouterState.Leader, null, "unknown")]
    public void WhenBorderRouterStateIsDescribed_ThenItSaysWhetherTheBorderRouterAnswers(bool isMatterServerConnected, ThreadBorderRouterState? state, string? problem, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, MatterThreadText.GetBorderRouterState(isMatterServerConnected, state, problem));
    }

    [Theory]
    [InlineData(ThreadBorderRouterState.Leader, "Home", "on (leader)")]
    [InlineData(ThreadBorderRouterState.Router, "Home", "on (router)")]
    [InlineData(ThreadBorderRouterState.Child, "Home", "on (child)")]
    [InlineData(ThreadBorderRouterState.Detached, "Home", "connecting")]
    [InlineData(ThreadBorderRouterState.Disabled, "Home", "off")]
    [InlineData(ThreadBorderRouterState.Disabled, null, "no network")]
    [InlineData(null, null, null)]
    public void WhenThreadStateIsDescribed_ThenItNamesTheRoleOfTheBorderRouter(ThreadBorderRouterState? state, string? networkName, string? expected)
    {
        // Act & Assert
        Assert.Equal(expected, MatterThreadText.GetThreadState(state, networkName));
    }

    [Fact]
    public void WhenTheMatterServerIsNotConnected_ThenTheThreadStateIsNotShown()
    {
        // Arrange
        using var controller = new MatterController(NullLogger<MatterController>.Instance);

        // Act & Assert
        Assert.Null(MatterThreadText.GetThreadState(controller));
    }

    [Theory]
    [InlineData(true, ThreadBorderRouterState.Leader, null, Color.Success)]
    [InlineData(true, ThreadBorderRouterState.Leader, "Thread is off.", Color.Warning)]
    [InlineData(true, ThreadBorderRouterState.Disabled, null, Color.Default)]
    [InlineData(false, ThreadBorderRouterState.Leader, null, Color.Default)]
    [InlineData(false, null, "It cannot be reached.", Color.Default)]
    public void WhenStateColorIsChosen_ThenItIsNeutralWhileTheMatterServerIsNotConnected(bool isMatterServerConnected, ThreadBorderRouterState? state, string? problem, Color expected)
    {
        // Act & Assert
        Assert.Equal(expected, MatterThreadText.GetColor(isMatterServerConnected, state, problem));
    }
}
