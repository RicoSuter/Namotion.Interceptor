using System.Text.Json.Nodes;
using Namotion.Devices.Matter.Capabilities;
using Namotion.Devices.Matter.Devices.Sensors;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Capabilities;

public class MatterBatteryTests
{
    private const uint ReplaceableBattery = (uint)(PowerSource.Feature.Battery | PowerSource.Feature.Replaceable);

    /// <summary>
    /// A Thread door sensor shaped like an Eve Door and Window: a Contact Sensor on endpoint 1 with a revision 1 Power
    /// Source without EndpointList, which reports a full replaceable battery.
    /// </summary>
    private static MatterNodeBuilder CreateDoorSensor(uint? powerSourceFeatures = ReplaceableBattery)
    {
        var builder = new MatterNodeBuilder(4, "Door Sensor")
            .Endpoint(1, 0, [DeviceTypes.ContactSensor], BooleanState.Id, PowerSource.Id)
            .Attribute(1, BooleanState.Id, BooleanState.Attributes.StateValue, true)
            .Attribute(1, PowerSource.Id, Globals.Attributes.ClusterRevision, 1)
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.Status, 1)
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.Order, 0)
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.Description, "Battery")
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.BatVoltage, 3566)
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.BatPercentRemaining, 200)
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.BatChargeLevel, 0)
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.BatReplaceability, 2);
        return powerSourceFeatures is { } features ? builder.Attribute(1, PowerSource.Id, Globals.Attributes.FeatureMap, features) : builder;
    }

    [Fact]
    public async Task WhenDoorSensorHasABatteryOnItsEndpoint_ThenTheContactSensorShowsItFullAndNotLow()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateDoorSensor().Build());

        // Assert
        var node = session.Controller.Nodes[4];
        var sensor = Assert.IsType<MatterContactSensor>(node.Devices[1]);
        var battery = Assert.IsType<MatterBattery>(sensor.Battery);
        Assert.Equal(1m, battery.BatteryLevel);
        Assert.False(battery.IsBatteryLow);
        Assert.Equal("Battery", battery.Title);
        Assert.Null(node.Battery);
    }

    [Theory]
    [InlineData(0, 200, false)]
    [InlineData(1, 200, true)]
    [InlineData(2, 200, true)]
    [InlineData(null, 20, true)]
    [InlineData(null, 21, false)]
    public async Task WhenBatteryReportsChargeLevelOrPercent_ThenLowFollowsTheChargeLevelElseTheLevel(int? chargeLevel, int percentRemaining, bool isLow)
    {
        // Arrange
        var builder = CreateDoorSensor()
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.BatPercentRemaining, percentRemaining)
            .Attribute(1, PowerSource.Id, PowerSource.Attributes.BatChargeLevel, chargeLevel);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        Assert.Equal(isLow, session.Controller.Nodes[4].Devices[1].Battery!.IsBatteryLow);
    }

    [Fact]
    public async Task WhenBatteryPercentIsUpdated_ThenTheBatteryShowsIt()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateDoorSensor().Build());
        var battery = session.Controller.Nodes[4].Devices[1].Battery;

        // Act
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(4, $"1/{PowerSource.Id}/{PowerSource.Attributes.BatPercentRemaining}", 100));

        // Assert
        Assert.Equal(0.5m, battery?.BatteryLevel);
    }

    [Fact]
    public async Task WhenPowerSourceIsOnEndpoint0_ThenTheNodeShowsTheBattery()
    {
        // Arrange
        var builder = new MatterNodeBuilder(4)
            .Attribute(0, Descriptor.Id, Descriptor.Attributes.ServerList, new JsonArray(Descriptor.Id, BasicInformation.Id, PowerSource.Id))
            .Attribute(0, PowerSource.Id, Globals.Attributes.FeatureMap, ReplaceableBattery)
            .Attribute(0, PowerSource.Id, PowerSource.Attributes.BatPercentRemaining, 100)
            .Endpoint(1, 0, [DeviceTypes.ContactSensor], BooleanState.Id);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        var node = session.Controller.Nodes[4];
        Assert.Equal(0.5m, node.Battery?.BatteryLevel);
        Assert.Null(node.Devices[1].Battery);
    }

    [Fact]
    public async Task WhenBridgedDeviceHasAPowerSource_ThenTheBridgedDeviceShowsTheBattery()
    {
        // Arrange
        var builder = new MatterNodeBuilder(9, "Bridge")
            .Endpoint(1, 0, [DeviceTypes.Aggregator])
            .Endpoint(2, 1, [DeviceTypes.ContactSensor, DeviceTypes.BridgedNode], BooleanState.Id, BridgedDeviceBasicInformation.Id, PowerSource.Id)
            .Attribute(2, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.Reachable, true)
            .Attribute(2, PowerSource.Id, Globals.Attributes.FeatureMap, (uint)PowerSource.Feature.Battery)
            .Attribute(2, PowerSource.Id, PowerSource.Attributes.BatPercentRemaining, 50);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        var node = session.Controller.Nodes[9];
        Assert.Equal(0.25m, node.Devices[2].Battery?.BatteryLevel);
        Assert.Null(node.Battery);
    }

    [Fact]
    public async Task WhenPowerSourceIsWiredOnly_ThenThereIsNoBattery()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateDoorSensor((uint)PowerSource.Feature.Wired).Build());

        // Assert
        Assert.Null(session.Controller.Nodes[4].Devices[1].Battery);
    }

    [Fact]
    public async Task WhenFeatureMapArrivesLater_ThenTheBatteryIsAdded()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateDoorSensor(powerSourceFeatures: null).Build());
        var sensor = session.Controller.Nodes[4].Devices[1];
        var batteryWithoutFeatureMap = sensor.Battery;

        // Act
        await session.SendAndWaitAsync("node_updated", CreateDoorSensor().Build());

        // Assert
        Assert.Null(batteryWithoutFeatureMap);
        Assert.Equal(1m, sensor.Battery?.BatteryLevel);
    }

    [Fact]
    public async Task WhenConnectionIsLost_ThenTheBatteryStaysWithoutValues()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateDoorSensor().Build());
        var sensor = session.Controller.Nodes[4].Devices[1];
        var battery = sensor.Battery;

        // Act
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => !session.Controller.IsConnected);

        // Assert
        Assert.NotNull(battery);
        Assert.Same(battery, sensor.Battery);
        Assert.Null(battery.BatteryLevel);
        Assert.Null(battery.IsBatteryLow);
    }

    [Fact]
    public async Task WhenNodeIsUpdated_ThenTheBatteryIsKeptUntilItsFeatureGoes()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateDoorSensor().Build());
        var sensor = session.Controller.Nodes[4].Devices[1];
        var battery = sensor.Battery;

        // Act
        await session.SendAndWaitAsync("node_updated", CreateDoorSensor().Unavailable().Build());
        var batteryWhileUnavailable = sensor.Battery;
        var levelWhileUnavailable = battery?.BatteryLevel;
        await session.SendAndWaitAsync("node_updated", CreateDoorSensor().Build());
        var batteryWhenAvailable = sensor.Battery;
        await session.SendAndWaitAsync("node_updated", CreateDoorSensor((uint)PowerSource.Feature.Wired).Build());

        // Assert
        Assert.NotNull(battery);
        Assert.Same(battery, batteryWhileUnavailable);
        Assert.Null(levelWhileUnavailable);
        Assert.Same(battery, batteryWhenAvailable);
        Assert.Equal(1m, battery.BatteryLevel);
        Assert.Null(sensor.Battery);
    }
}
