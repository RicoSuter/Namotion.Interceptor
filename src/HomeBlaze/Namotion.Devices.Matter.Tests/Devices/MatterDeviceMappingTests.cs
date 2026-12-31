using System.Reactive.Concurrency;
using System.Text.Json.Nodes;
using HomeBlaze.Abstractions.Devices.Light;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Devices;
using Namotion.Devices.Matter.Devices.Lights;
using Namotion.Devices.Matter.Devices.Sensors;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Devices;

public class MatterDeviceMappingTests
{
    private const uint ColorFeatures = (uint)(ColorControl.Feature.HueSaturation | ColorControl.Feature.Xy | ColorControl.Feature.ColorTemperature);

    private static MatterNodeBuilder CreateColorLight(int colorMode) => new MatterNodeBuilder(3)
        .Endpoint(1, 0, [DeviceTypes.ExtendedColorLight], OnOff.Id, LevelControl.Id, ColorControl.Id)
        .Attribute(1, OnOff.Id, OnOff.Attributes.OnOff, true)
        .Attribute(1, LevelControl.Id, LevelControl.Attributes.CurrentLevel, 127)
        .Attribute(1, LevelControl.Id, LevelControl.Attributes.MinLevel, 1)
        .Attribute(1, LevelControl.Id, LevelControl.Attributes.MaxLevel, 254)
        .Attribute(1, ColorControl.Id, Globals.Attributes.FeatureMap, ColorFeatures)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.ColorMode, colorMode)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.EnhancedColorMode, colorMode)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.CurrentHue, 0)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.CurrentSaturation, 254)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.CurrentX, 20493)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.CurrentY, 21561)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.ColorTemperatureMireds, 500)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.ColorTempPhysicalMinMireds, 153)
        .Attribute(1, ColorControl.Id, ColorControl.Attributes.ColorTempPhysicalMaxMireds, 500);

    [Fact]
    public async Task WhenAttributeIsUpdated_ThenDerivedDeviceValueChangesWithNotification()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        var light = (MatterOnOffLight)session.Controller.Nodes[7].Devices[1];
        var changes = new List<string>();
        using var subscription = ((IInterceptorSubject)session.Controller).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Subscribe(change =>
            {
                lock (changes)
                {
                    changes.Add(change.Property.Name);
                }
            });

        // Act
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(7, "1/6/0", false));

        // Assert
        Assert.False(light.IsOn);
        lock (changes)
        {
            Assert.Contains(nameof(MatterOnOffLight.IsOn), changes);
        }
    }

    [Fact]
    public async Task WhenClusterLeavesAndReturns_ThenDerivedValueFollowsTheClusters()
    {
        // Arrange
        var node = MatterNodeBuilder.CreateLight().Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var light = (MatterOnOffLight)session.Controller.Nodes[7].Devices[1];
        var withoutOnOff = new MatterNodeBuilder(7).Endpoint(1, 0, [DeviceTypes.OnOffLight]).Build();

        // Act
        await session.SendAndWaitAsync("node_updated", withoutOnOff);
        var isOnWithout = light.IsOn;
        await session.SendAndWaitAsync("node_updated", node.DeepClone());

        // Assert
        Assert.Null(isOnWithout);
        Assert.Same(light, session.Controller.Nodes[7].Devices[1]);
        Assert.True(light.IsOn);
    }

    [Fact]
    public async Task WhenLightIsInHueSaturationMode_ThenColorIsHsvAndColorTemperatureIsNull()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateColorLight(colorMode: 0).Build());

        // Assert
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];
        Assert.True(light.IsOn);
        Assert.Equal(0.5m, light.Brightness);
        Assert.Equal("#FF0000", light.Color);
        Assert.Null(light.ColorTemperature);
    }

    [Fact]
    public async Task WhenLightIsInXyMode_ThenColorComesFromTheChromaticity()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateColorLight(colorMode: 1).Build());

        // Assert
        Assert.Equal("#FFFFFF", ((MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1]).Color);
    }

    [Fact]
    public async Task WhenLightIsInColorTemperatureMode_ThenColorIsNullAndColorTemperatureIsWarm()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateColorLight(colorMode: 2).Build());

        // Assert
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];
        Assert.Null(light.Color);
        Assert.Equal(0m, light.ColorTemperature);
    }

    [Fact]
    public async Task WhenLightIsTurnedOn_ThenOnCommandIsSentToItsEndpoint()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateColorLight(colorMode: 0).Build());
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];

        // Act
        await light.TurnOnAsync(CancellationToken.None);

        // Assert
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal(3, arguments["node_id"]!.GetValue<int>());
        Assert.Equal(1, arguments["endpoint_id"]!.GetValue<int>());
        Assert.Equal(6, arguments["cluster_id"]!.GetValue<int>());
        Assert.Equal("on", arguments["command_name"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(0.5, "moveToLevelWithOnOff", 127)]
    [InlineData(0, "off", null)]
    public async Task WhenBrightnessIsSet_ThenLevelOrOffIsSent(double brightness, string commandName, int? level)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateColorLight(colorMode: 0).Build());
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];

        // Act
        await light.SetBrightnessAsync((decimal)brightness, CancellationToken.None);

        // Assert
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal(commandName, arguments["command_name"]!.GetValue<string>());
        Assert.Equal(level, arguments["payload"]!["level"]?.GetValue<int>());
    }

    [Fact]
    public async Task WhenColorTemperatureIsSet_ThenMiredsAreSentToApplyWhileOff()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateColorLight(colorMode: 2).Build());
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];

        // Act
        await light.SetColorTemperatureAsync(1m, CancellationToken.None);

        // Assert
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal("moveToColorTemperature", arguments["command_name"]!.GetValue<string>());
        Assert.Equal(153, arguments["payload"]!["colorTemperatureMireds"]!.GetValue<int>());
        AssertExecutesIfOff(arguments);
    }

    [Fact]
    public async Task WhenColorIsSetOnAnXyLight_ThenMoveToColorIsSentToApplyWhileOff()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateColorLight(colorMode: 1).Build());
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];

        // Act
        await light.SetColorAsync("#FF0000", CancellationToken.None);

        // Assert
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal("moveToColor", arguments["command_name"]!.GetValue<string>());
        Assert.Equal(MatterConversions.ToChromaticity(MatterConversions.ToXy("#FF0000").X), arguments["payload"]!["colorX"]!.GetValue<ushort>());
        AssertExecutesIfOff(arguments);
    }

    [Fact]
    public async Task WhenColorIsSetOnAHueSaturationLight_ThenMoveToHueAndSaturationIsSentToApplyWhileOff()
    {
        // Arrange
        var node = CreateColorLight(colorMode: 0)
            .Attribute(1, ColorControl.Id, Globals.Attributes.FeatureMap, (uint)ColorControl.Feature.HueSaturation)
            .Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];

        // Act
        await light.SetColorAsync("#FF0000", CancellationToken.None);

        // Assert
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal("moveToHueAndSaturation", arguments["command_name"]!.GetValue<string>());
        Assert.Equal(MatterConversions.ToSaturation(1), arguments["payload"]!["saturation"]!.GetValue<int>());
        AssertExecutesIfOff(arguments);
    }

    // A color command applies also while the light is off, so the light shows the color at the next turn-on.
    private static void AssertExecutesIfOff(JsonNode arguments)
    {
        Assert.Equal((int)ColorControl.OptionsBitmap.ExecuteIfOff, arguments["payload"]!["optionsMask"]!.GetValue<int>());
        Assert.Equal((int)ColorControl.OptionsBitmap.ExecuteIfOff, arguments["payload"]!["optionsOverride"]!.GetValue<int>());
    }

    [Fact]
    public async Task WhenBitmapParameterIsLeftEmpty_ThenNoFlagsAreSent()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        var onOff = (OnOffCluster)session.Controller.Nodes[7].Devices[1].Clusters[OnOff.Id];

        // Act
        await onOff.OnWithTimedOffAsync(null, 100, 0);

        // Assert
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal("onWithTimedOff", arguments["command_name"]!.GetValue<string>());
        Assert.Equal(0, arguments["payload"]!["onOffControl"]!.GetValue<int>());
    }

    [Fact]
    public async Task WhenLightLacksItsClusters_ThenCapabilitiesAreNullAndSettersAreNotSupported()
    {
        // Arrange
        var node = new MatterNodeBuilder(3).Endpoint(1, 0, [DeviceTypes.ExtendedColorLight], OnOff.Id).Build();
        await using var session = await MatterTestSession.StartAsync(node);
        var light = (MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1];

        // Act & Assert
        Assert.Null(light.Brightness);
        Assert.Null(light.Color);
        Assert.Null(light.ColorTemperature);
        await Assert.ThrowsAsync<NotSupportedException>(() => light.SetBrightnessAsync(0.5m, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => light.SetColorAsync("#FF0000", CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => light.SetColorTemperatureAsync(0.5m, CancellationToken.None));
    }

    [Fact]
    public async Task WhenLightIsAnOnOffLight_ThenItOffersNoBrightnessOrColor()
    {
        // Arrange
        var node = new MatterNodeBuilder(3).Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id, LevelControl.Id).Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        var light = session.Controller.Nodes[3].Devices[1];
        Assert.IsAssignableFrom<ILightbulb>(light);
        Assert.False(light is IBrightnessState or IColorTemperatureState or IColorState);
    }

    [Fact]
    public async Task WhenColorLightLacksTheColorTemperatureFeature_ThenColorTemperatureIsNull()
    {
        // Arrange
        var node = CreateColorLight(colorMode: 2)
            .Attribute(1, ColorControl.Id, Globals.Attributes.FeatureMap, (uint)(ColorControl.Feature.HueSaturation | ColorControl.Feature.Xy))
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        Assert.Null(((MatterExtendedColorLight)session.Controller.Nodes[3].Devices[1]).ColorTemperature);
    }

    [Fact]
    public async Task WhenSensorsReport_ThenDevicesShowHomeBlazeUnits()
    {
        // Arrange
        var node = new MatterNodeBuilder(4)
            .Endpoint(1, 0, [DeviceTypes.TemperatureSensor], TemperatureMeasurement.Id)
            .Attribute(1, TemperatureMeasurement.Id, TemperatureMeasurement.Attributes.MeasuredValue, 2150)
            .Endpoint(2, 0, [DeviceTypes.HumiditySensor], RelativeHumidityMeasurement.Id)
            .Attribute(2, RelativeHumidityMeasurement.Id, RelativeHumidityMeasurement.Attributes.MeasuredValue, 4512)
            .Endpoint(3, 0, [DeviceTypes.LightSensor], IlluminanceMeasurement.Id)
            .Attribute(3, IlluminanceMeasurement.Id, IlluminanceMeasurement.Attributes.MeasuredValue, 40001)
            .Endpoint(4, 0, [DeviceTypes.OccupancySensor], OccupancySensing.Id)
            .Attribute(4, OccupancySensing.Id, OccupancySensing.Attributes.Occupancy, 1)
            .Endpoint(5, 0, [DeviceTypes.ContactSensor], BooleanState.Id)
            .Attribute(5, BooleanState.Id, BooleanState.Attributes.StateValue, false)
            .Endpoint(6, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Attribute(6, OnOff.Id, OnOff.Attributes.OnOff, true)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        var devices = session.Controller.Nodes[4].Devices;
        Assert.Equal(21.5m, ((MatterTemperatureSensor)devices[1]).Temperature);
        Assert.Equal(0.4512m, ((MatterHumiditySensor)devices[2]).Humidity);
        Assert.Equal(10000m, ((MatterLightSensor)devices[3]).Illuminance);
        Assert.True(((MatterOccupancySensor)devices[4]).IsPresent);
        Assert.Equal(DoorState.Open, ((MatterContactSensor)devices[5]).DoorState);
        Assert.True(((MatterPlug)devices[6]).IsOn);
    }

    [Fact]
    public async Task WhenDeviceHasLabels_ThenTitleUsesItsBridgedLabelElseTheNodeLabelElseTheProductName()
    {
        // Arrange
        var node = new MatterNodeBuilder(4, "Product")
            .Endpoint(1, 0, [DeviceTypes.OnOffLight, DeviceTypes.BridgedNode], OnOff.Id, BridgedDeviceBasicInformation.Id)
            .Attribute(1, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.NodeLabel, "Bridged")
            .Endpoint(2, 0, [DeviceTypes.OnOffLight], OnOff.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);
        var titleWithoutNodeLabel = session.Controller.Nodes[4].Devices[2].Title;
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(4, "0/40/5", "Node"));

        // Assert
        Assert.Equal("Bridged", session.Controller.Nodes[4].Devices[1].Title);
        Assert.Equal("Product", titleWithoutNodeLabel);
        Assert.Equal("Node", session.Controller.Nodes[4].Devices[2].Title);
    }

    [Fact]
    public async Task WhenBridgedDeviceHasNoLabel_ThenTitleIsItsBridgedProductNameAndNotTheBridgeLabel()
    {
        // Arrange
        var node = new MatterNodeBuilder(4, "Bridge")
            .Attribute(0, BasicInformation.Id, BasicInformation.Attributes.NodeLabel, "Living Room Bridge")
            .Endpoint(1, 0, [DeviceTypes.OnOffLight, DeviceTypes.BridgedNode], OnOff.Id, BridgedDeviceBasicInformation.Id)
            .Attribute(1, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.ProductName, "Hue Go")
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        Assert.Equal("Hue Go", session.Controller.Nodes[4].Devices[1].Title);
    }

    [Fact]
    public async Task WhenBridgedDeviceHasNoNameAtAll_ThenTitleIsTheBridgeNameWithTheEndpointNumber()
    {
        // Arrange
        var node = new MatterNodeBuilder(4, "Bridge")
            .Attribute(0, BasicInformation.Id, BasicInformation.Attributes.NodeLabel, "Living Room Bridge")
            .Endpoint(3, 0, [DeviceTypes.OnOffLight, DeviceTypes.BridgedNode], OnOff.Id, BridgedDeviceBasicInformation.Id)
            .Attribute(3, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.NodeLabel, "")
            .Attribute(3, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.ProductName, "")
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        Assert.Equal("Living Room Bridge 3", session.Controller.Nodes[4].Devices[3].Title);
    }

    [Fact]
    public async Task WhenNodeNamesAreEmpty_ThenTitleIsNullAndNotEmpty()
    {
        // Arrange
        var node = new MatterNodeBuilder(4, "")
            .Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(2, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        Assert.All(session.Controller.Nodes[4].Devices.Values, device => Assert.Null(device.Title));
    }

    [Fact]
    public async Task WhenTopLevelDevicesShareAFallbackName_ThenTheirTitlesGetTheEndpointNumber()
    {
        // Arrange
        var node = new MatterNodeBuilder(4, "Power Strip")
            .Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(2, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);
        var titlesWithoutNodeLabel = session.Controller.Nodes[4].Devices.Values.Select(device => device.Title).ToArray();
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(4, "0/40/5", "Kitchen"));

        // Assert
        Assert.Equal(new string?[] { "Power Strip 1", "Power Strip 2" }, titlesWithoutNodeLabel);
        Assert.Equal(new string?[] { "Kitchen 1", "Kitchen 2" }, session.Controller.Nodes[4].Devices.Values.Select(device => device.Title));
    }

    [Fact]
    public async Task WhenPartsShareAFallbackName_ThenTheirTitlesGetTheEndpointNumberAndTheDeviceKeepsTheName()
    {
        // Arrange
        var node = new MatterNodeBuilder(4, "Sensor")
            .Endpoint(1, 0, [DeviceTypes.PowerSource], PowerSource.Id)
            .Endpoint(2, 1, [DeviceTypes.TemperatureSensor], TemperatureMeasurement.Id)
            .Endpoint(3, 1, [DeviceTypes.HumiditySensor], RelativeHumidityMeasurement.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        var device = session.Controller.Nodes[4].Devices[1];
        Assert.Equal("Sensor", device.Title);
        Assert.Equal(new string?[] { "Sensor 2", "Sensor 3" }, device.Parts.Values.Select(part => part.Title));
    }

    [Fact]
    public async Task WhenPartsBelongToABridgedDevice_ThenTheyTakeItsIdentityAndNotTheBridges()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(MatterTestSession.ReadFixtureNode("bridge_node.json"));

        // Assert
        var node = session.Controller.Nodes[1];
        var composedSensor = node.Devices[4];
        Assert.Equal("Composed Sensor", composedSensor.Title);
        Assert.All(composedSensor.Parts.Values, part =>
        {
            Assert.Equal("COMPOSED-SENSOR-1", part.SerialNumber);
            Assert.Null(part.Manufacturer);
        });
        Assert.Equal(new string?[] { "Composed Sensor 5", "Composed Sensor 6" }, composedSensor.Parts.Values.Select(part => part.Title));
        Assert.Equal("Test Bridge", node.Devices[1].Title);
        Assert.Equal("Test Vendor", node.Devices[1].Manufacturer);
    }

    [Fact]
    public async Task WhenNodeAndBridgedDevicesReportSoftwareVersions_ThenABridgedDeviceShowsItsOwnAndAnyOtherDeviceTheNodes()
    {
        // Arrange
        var node = new MatterNodeBuilder(4)
            .Attribute(0, BasicInformation.Id, BasicInformation.Attributes.SoftwareVersionString, "1.2.3")
            .Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id)
            .Endpoint(2, 0, [DeviceTypes.OnOffLight, DeviceTypes.BridgedNode], OnOff.Id, BridgedDeviceBasicInformation.Id)
            .Attribute(2, BridgedDeviceBasicInformation.Id, BridgedDeviceBasicInformation.Attributes.SoftwareVersionString, "4.5")
            .Endpoint(3, 0, [DeviceTypes.OnOffLight, DeviceTypes.BridgedNode], OnOff.Id, BridgedDeviceBasicInformation.Id)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);

        // Assert
        var matterNode = session.Controller.Nodes[4];
        Assert.Equal("1.2.3", matterNode.SoftwareVersion);
        Assert.Equal("1.2.3", matterNode.Devices[1].SoftwareVersion);
        Assert.Equal("4.5", matterNode.Devices[2].SoftwareVersion);
        Assert.Null(matterNode.Devices[3].SoftwareVersion);
        Assert.Null(matterNode.AvailableSoftwareUpdate);
        Assert.Null(matterNode.Devices[2].AvailableSoftwareUpdate);
    }
}
