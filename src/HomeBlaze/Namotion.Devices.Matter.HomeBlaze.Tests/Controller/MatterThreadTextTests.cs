using Microsoft.Extensions.Logging.Abstractions;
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
}
