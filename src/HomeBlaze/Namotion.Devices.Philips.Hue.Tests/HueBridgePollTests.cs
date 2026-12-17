using System.Reactive.Concurrency;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueBridgePollTests
{
    [Fact]
    public async Task WhenTheBridgeIsPolled_ThenTheDevicesAndGroupsAreCreated()
    {
        // Arrange
        await using var harness = HueBridgePollHarness.Create(firstLightChanges: false);

        // Act
        await harness.PollAsync();

        // Assert
        var bridge = harness.Bridge;
        Assert.Equal(40, bridge.Lights.Count);
        Assert.Equal(12, bridge.ButtonDevices.Count);
        Assert.All(bridge.ButtonDevices.Values, device => Assert.Equal(4, device.Buttons.Length));
        Assert.Equal(3, bridge.MotionSensors.Count);
        Assert.Equal(21.5m, bridge.MotionSensors.Values.First().Temperature);
        Assert.Single(bridge.OtherDevices);
        Assert.Equal(10, bridge.Rooms.Count);
        Assert.Equal(5, bridge.Zones.Count);
        Assert.All(bridge.Zones.Values, zone => Assert.Equal(6, zone.Lights.Count));
        Assert.NotNull(bridge.LastUpdated);
    }

    [Fact]
    public async Task WhenAPollReturnsUnchangedResources_ThenOnlyLastUpdatedChanges()
    {
        // Arrange
        await using var harness = HueBridgePollHarness.Create(firstLightChanges: false);
        await harness.PollAsync();
        var lights = harness.Bridge.Lights;
        var buttons = harness.Bridge.ButtonDevices.Values.First().Buttons;

        var changes = new List<SubjectPropertyChange>();
        using var subscription = harness.Context
            .GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Subscribe(changes.Add);

        // Act
        await harness.PollAsync();

        // Assert
        Assert.NotEmpty(changes);
        Assert.All(changes, change => Assert.Equal("LastUpdated", change.Property.Name));
        Assert.Same(lights, harness.Bridge.Lights);
        Assert.Same(buttons, harness.Bridge.ButtonDevices.Values.First().Buttons);
    }

    [Fact]
    public async Task WhenALightChangesBetweenPolls_ThenItsStateAndItsGroupsAreUpdated()
    {
        // Arrange - the first poll returns light 1 on and dimmed to 42.5 %, the second one off at full brightness.
        await using var harness = HueBridgePollHarness.Create(firstLightChanges: true);
        await harness.PollAsync();
        var light = harness.Bridge.Lights.Values.Single(lightbulb => lightbulb.Title!.StartsWith("Light 1 "));
        var zone = harness.Bridge.Zones.Values.First(group => group.Lights.ContainsValue(light));
        Assert.True(light.IsOn);
        Assert.Equal(0.425m, light.Brightness);
        var lumenWhileOn = zone.Lumen;

        // Act
        await harness.PollAsync();

        // Assert
        Assert.False(light.IsOn);
        Assert.Equal(1m, light.Brightness);
        Assert.NotEqual(lumenWhileOn, zone.Lumen);
    }

    [Fact]
    public async Task WhenAnEventChangedALightAndThePollIsUnchanged_ThenThePollRestoresThePolledState()
    {
        // Arrange - the poll reconciles state the event stream got wrong, also when the bridge's answer did not
        // change since the previous poll.
        await using var harness = HueBridgePollHarness.Create(firstLightChanges: false);
        await harness.PollAsync();
        var light = harness.Bridge.Lights.Values.Single(lightbulb => lightbulb.Title!.StartsWith("Light 1 "));
        Assert.False(light.IsOn);
        var polledResource = light.LightResource;
        light.LightResource = new HueApi.Models.Light
        {
            Id = polledResource.Id,
            Type = polledResource.Type,
            On = new HueApi.Models.On { IsOn = true }
        };
        Assert.True(light.IsOn);

        // Act
        await harness.PollAsync();

        // Assert
        Assert.False(light.IsOn);
        Assert.Same(polledResource, light.LightResource);
    }
}
