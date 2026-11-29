using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests;

public class MatterDeviceClassTests
{
    [Fact]
    public async Task WhenBridgeDumpIsApplied_ThenEndpointsGetTheirDeviceClasses()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(MatterTestSession.ReadFixtureNode("bridge_node.json"));

        // Assert
        var node = session.Controller.Nodes[1];
        Assert.IsType<MatterOnOffLight>(node.Devices[1]);
        Assert.IsType<MatterOnOffLight>(node.Devices[3]);
        Assert.IsType<MatterDevice>(node.Devices[4]);
        Assert.IsType<MatterTemperatureSensor>(node.Devices[4].Parts[5]);
        Assert.IsType<MatterHumiditySensor>(node.Devices[4].Parts[6]);
        Assert.IsType<MatterTemperatureSensor>(node.Devices[7].Parts[9]);
    }

    [Theory]
    [InlineData(new uint[] { DeviceTypes.TemperatureSensor, DeviceTypes.HumiditySensor }, typeof(MatterTemperatureSensor))]
    [InlineData(new uint[] { DeviceTypes.OnOffPlugInUnit, DeviceTypes.OnOffLight }, typeof(MatterOnOffLight))]
    [InlineData(new uint[] { DeviceTypes.OnOffLight, DeviceTypes.DimmableLight }, typeof(MatterDimmableLight))]
    [InlineData(new uint[] { DeviceTypes.DimmableLight, DeviceTypes.ColorTemperatureLight }, typeof(MatterColorTemperatureLight))]
    [InlineData(new uint[] { DeviceTypes.ColorTemperatureLight, DeviceTypes.ExtendedColorLight }, typeof(MatterExtendedColorLight))]
    [InlineData(new uint[] { DeviceTypes.ContactSensor }, typeof(MatterContactSensor))]
    [InlineData(new uint[] { DeviceTypes.OccupancySensor }, typeof(MatterOccupancySensor))]
    [InlineData(new uint[] { DeviceTypes.LightSensor }, typeof(MatterLightSensor))]
    [InlineData(new uint[] { DeviceTypes.DoorLock }, typeof(MatterDevice))]
    public async Task WhenEndpointDeclaresDeviceTypes_ThenTheClassFollowsThePriority(uint[] deviceTypes, Type expected)
    {
        // Arrange
        var node = new MatterNodeBuilder(5).Endpoint(1, 0, deviceTypes).Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        Assert.IsType(expected, session.Controller.Nodes[5].Devices[1]);
    }

    [Theory]
    [InlineData(2u, typeof(MatterButton))]
    [InlineData(1u, typeof(MatterDevice))]
    public async Task WhenGenericSwitchIsMomentaryOrLatching_ThenOnlyMomentaryIsAButton(uint featureMap, Type expected)
    {
        // Arrange
        var node = new MatterNodeBuilder(5)
            .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
            .Attribute(1, Switch.Id, Globals.Attributes.FeatureMap, featureMap)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        Assert.IsType(expected, session.Controller.Nodes[5].Devices[1]);
    }
}
