using HueApi.Models;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

/// <summary>
/// Every poll updates the groups and button devices with the lights and buttons it found. When they are the
/// ones the subject already holds, in the same order, the collection is kept so that the poll is no structural write.
/// </summary>
public class HueUnchangedCollectionTests
{
    [Fact]
    public void WhenGroupIsUpdatedWithTheSameLights_ThenLightsIsKept()
    {
        // Arrange
        var light1 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var light2 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var room = TestHelpers.CreateRoom();
        var group = new HueGroup(room, null, [light1, light2], null!);
        var lights = group.Lights;

        // Act
        group.Update(room, null, [light1, light2]);

        // Assert
        Assert.Same(lights, group.Lights);
    }

    [Fact]
    public void WhenGroupIsUpdatedWithTheSameLightsInAnotherOrder_ThenLightsFollowsTheNewOrder()
    {
        // Arrange
        var light1 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var light2 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var room = TestHelpers.CreateRoom();
        var group = new HueGroup(room, null, [light1, light2], null!);

        // Act
        group.Update(room, null, [light2, light1]);

        // Assert
        Assert.Equal([light2, light1], group.Lights.Values);
    }

    [Fact]
    public void WhenGroupIsUpdatedWithOtherLights_ThenLightsIsReplaced()
    {
        // Arrange
        var light1 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var light2 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var light3 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var room = TestHelpers.CreateRoom();
        var group = new HueGroup(room, null, [light1, light2], null!);

        // Act
        group.Update(room, null, [light1, light3]);

        // Assert
        Assert.Equal(2, group.Lights.Count);
        Assert.Same(light1, group.Lights[light1.ResourceId.ToString()]);
        Assert.Same(light3, group.Lights[light3.ResourceId.ToString()]);
    }

    [Fact]
    public void WhenGroupIsUpdatedWithFewerLights_ThenLightsIsReplaced()
    {
        // Arrange
        var light1 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var light2 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 50.0);
        var room = TestHelpers.CreateRoom();
        var group = new HueGroup(room, null, [light1, light2], null!);

        // Act
        group.Update(room, null, [light1]);

        // Assert
        Assert.Same(light1, Assert.Single(group.Lights.Values));
    }

    [Fact]
    public void WhenButtonDeviceIsUpdatedWithTheSameButtons_ThenButtonsIsKept()
    {
        // Arrange
        var button1 = TestHelpers.CreateButtonResource(null);
        var button2 = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([button1, button2]);
        var buttons = buttonDevice.Buttons;

        // Act
        buttonDevice.Update(
            TestHelpers.CreateDevice("RWL021", "Test Button Device"),
            TestHelpers.CreateZigbeeConnectivity(ConnectivityStatus.connected),
            null,
            [button1, button2]);

        // Assert
        Assert.Same(buttons, buttonDevice.Buttons);
    }

    [Fact]
    public void WhenButtonDeviceIsUpdatedWithANewButton_ThenButtonsIsReplaced()
    {
        // Arrange
        var button1 = TestHelpers.CreateButtonResource(null);
        var button2 = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([button1]);
        var existingButton = buttonDevice.Buttons[0];

        // Act
        buttonDevice.Update(
            TestHelpers.CreateDevice("RWL021", "Test Button Device"),
            TestHelpers.CreateZigbeeConnectivity(ConnectivityStatus.connected),
            null,
            [button1, button2]);

        // Assert
        Assert.Equal(2, buttonDevice.Buttons.Length);
        Assert.Same(existingButton, buttonDevice.Buttons[0]);
        Assert.Equal(button2.Id, buttonDevice.Buttons[1].ResourceId);
    }
}
