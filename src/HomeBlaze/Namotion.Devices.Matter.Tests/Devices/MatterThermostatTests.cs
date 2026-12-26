using System.Text.Json.Nodes;
using HomeBlaze.Abstractions.Devices.Climate;
using Namotion.Devices.Matter.Devices;
using Namotion.Matter;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Devices;

public class MatterThermostatTests
{
    private const uint HeatAndCool = (uint)(Thermostat.Feature.Heating | Thermostat.Feature.Cooling);

    private static MatterNodeBuilder CreateThermostat(uint featureMap, int occupancy = 1) => new MatterNodeBuilder(6)
        .Endpoint(1, 0, [DeviceTypes.Thermostat], Thermostat.Id)
        .Attribute(1, Thermostat.Id, Globals.Attributes.FeatureMap, featureMap)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.LocalTemperature, 2134)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.Occupancy, occupancy)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.OccupiedHeatingSetpoint, 2100)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.OccupiedCoolingSetpoint, 2600)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.UnoccupiedHeatingSetpoint, 1600)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.UnoccupiedCoolingSetpoint, 3000)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.SystemMode, (int)Thermostat.SystemModeEnum.Auto)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.ThermostatRunningState, (uint)Thermostat.RelayStateBitmap.Heat);

    private static MatterThermostat GetThermostat(MatterTestSession session) => (MatterThermostat)session.Controller.Nodes[6].Devices[1];

    private static async Task<JsonNode?> ReadWrittenValueAsync(MatterTestSession session, string attributePath)
    {
        var arguments = (await session.Server.ReadRequestAsync("write_attribute"))["args"]!;
        Assert.Equal(attributePath, arguments["attribute_path"]!.GetValue<string>());
        return arguments["value"];
    }

    [Fact]
    public async Task WhenThermostatReports_ThenItsValuesAreInHomeBlazeUnits()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool).Build());
        var thermostat = GetThermostat(session);

        // Assert
        Assert.Equal(21.34m, thermostat.Temperature);
        Assert.Equal(21m, thermostat.HeatingSetpoint);
        Assert.Equal(26m, thermostat.CoolingSetpoint);
        Assert.Equal(ThermostatMode.HeatCool, thermostat.ThermostatMode);
        Assert.Equal(ThermostatRunningState.Heating, thermostat.ThermostatRunningState);
        Assert.Equal("Thermostat", thermostat.IconName);
    }

    [Theory]
    [InlineData(true, 0, 16, 30)]
    [InlineData(true, 1, 21, 26)]
    [InlineData(false, 0, 21, 26)]
    public async Task WhenOccupancyIsReported_ThenTheSetpointsInEffectAreShown(bool hasOccupancyFeature, int occupancy, int heating, int cooling)
    {
        // Arrange
        var featureMap = HeatAndCool | (hasOccupancyFeature ? (uint)Thermostat.Feature.Occupancy : 0);

        // Act
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(featureMap, occupancy).Build());
        var thermostat = GetThermostat(session);

        // Assert
        Assert.Equal((decimal?)heating, thermostat.HeatingSetpoint);
        Assert.Equal((decimal?)cooling, thermostat.CoolingSetpoint);
    }

    [Fact]
    public async Task WhenOccupancyChanges_ThenTheSetpointsFollow()
    {
        // Arrange
        var featureMap = HeatAndCool | (uint)Thermostat.Feature.Occupancy;
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(featureMap).Build());
        var thermostat = GetThermostat(session);

        // Act
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(6, "1/513/2", 0));

        // Assert
        Assert.Equal(16m, thermostat.HeatingSetpoint);
        Assert.Equal(30m, thermostat.CoolingSetpoint);
    }

    [Fact]
    public async Task WhenLocalTemperatureIsNotExposed_ThenTemperatureComesFromTemperatureMeasurement()
    {
        // Arrange
        var node = CreateThermostat(HeatAndCool | (uint)Thermostat.Feature.LocalTemperatureNotExposed)
            .Endpoint(1, 0, [DeviceTypes.Thermostat], Thermostat.Id, TemperatureMeasurement.Id)
            .Attribute(1, Thermostat.Id, Thermostat.Attributes.LocalTemperature, null)
            .Attribute(1, TemperatureMeasurement.Id, TemperatureMeasurement.Attributes.MeasuredValue, 2010)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);
        var thermostat = GetThermostat(session);

        // Assert
        Assert.Equal(20.1m, thermostat.Temperature);
    }

    [Theory]
    [InlineData((uint)Thermostat.Feature.Heating, 21, null)]
    [InlineData((uint)Thermostat.Feature.Cooling, null, 26)]
    public async Task WhenThermostatCannotHeatOrCool_ThenThatSetpointIsNullAndItsOperationIsDisabled(uint featureMap, int? heating, int? cooling)
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(featureMap).Build());
        var thermostat = GetThermostat(session);

        // Assert
        Assert.Equal((decimal?)heating, thermostat.HeatingSetpoint);
        Assert.Equal((decimal?)cooling, thermostat.CoolingSetpoint);
        Assert.Equal(heating is not null, thermostat.SetHeatingSetpoint_IsEnabled);
        Assert.Equal(cooling is not null, thermostat.SetCoolingSetpoint_IsEnabled);
    }

    [Fact]
    public async Task WhenOnlyTheFeatureMapIsReported_ThenEveryValueIsNull()
    {
        // Arrange
        var node = new MatterNodeBuilder(6)
            .Endpoint(1, 0, [DeviceTypes.Thermostat], Thermostat.Id)
            .Attribute(1, Thermostat.Id, Globals.Attributes.FeatureMap, HeatAndCool)
            .Build();

        // Act
        await using var session = await MatterTestSession.StartAsync(node);
        var thermostat = GetThermostat(session);

        // Assert
        Assert.Null(thermostat.Temperature);
        Assert.Null(thermostat.HeatingSetpoint);
        Assert.Null(thermostat.ThermostatMode);
        Assert.Null(thermostat.ThermostatRunningState);
    }

    [Theory]
    [InlineData(true, 1, "1/513/18")]
    [InlineData(true, 0, "1/513/20")]
    [InlineData(false, 0, "1/513/18")]
    public async Task WhenHeatingSetpointIsSet_ThenTheSetpointInEffectIsWrittenInHundredths(bool hasOccupancyFeature, int occupancy, string attributePath)
    {
        // Arrange
        var featureMap = HeatAndCool | (hasOccupancyFeature ? (uint)Thermostat.Feature.Occupancy : 0);
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(featureMap, occupancy).Build());
        var thermostat = GetThermostat(session);

        // Act
        await thermostat.SetHeatingSetpointAsync(21.5m, CancellationToken.None);

        // Assert
        Assert.Equal(2150, (await ReadWrittenValueAsync(session, attributePath))!.GetValue<int>());
    }

    [Theory]
    [InlineData(1, "1/513/17")]
    [InlineData(0, "1/513/19")]
    public async Task WhenCoolingSetpointIsSet_ThenTheSetpointInEffectIsWrittenInHundredths(int occupancy, string attributePath)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool | (uint)Thermostat.Feature.Occupancy, occupancy).Build());
        var thermostat = GetThermostat(session);

        // Act
        await thermostat.SetCoolingSetpointAsync(24.25m, CancellationToken.None);

        // Assert
        Assert.Equal(2425, (await ReadWrittenValueAsync(session, attributePath))!.GetValue<int>());
    }

    [Theory]
    [InlineData(ThermostatMode.Off, Thermostat.SystemModeEnum.Off)]
    [InlineData(ThermostatMode.Heat, Thermostat.SystemModeEnum.Heat)]
    [InlineData(ThermostatMode.Cool, Thermostat.SystemModeEnum.Cool)]
    [InlineData(ThermostatMode.HeatCool, Thermostat.SystemModeEnum.Auto)]
    public async Task WhenModeIsSet_ThenSystemModeIsWritten(ThermostatMode mode, Thermostat.SystemModeEnum expected)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool | (uint)Thermostat.Feature.AutoMode).Build());
        var thermostat = GetThermostat(session);

        // Act
        await thermostat.SetThermostatModeAsync(mode, CancellationToken.None);

        // Assert
        Assert.Equal((int)expected, (await ReadWrittenValueAsync(session, "1/513/28"))!.GetValue<int>());
    }

    [Fact]
    public async Task WhenThermostatCanOnlyHeat_ThenCoolingAndHeatCoolAreNotSupported()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat((uint)Thermostat.Feature.Heating).Build());
        var thermostat = GetThermostat(session);

        // Act & Assert
        await Assert.ThrowsAsync<NotSupportedException>(() => thermostat.SetCoolingSetpointAsync(24m, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => thermostat.SetThermostatModeAsync(ThermostatMode.Cool, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => thermostat.SetThermostatModeAsync(ThermostatMode.HeatCool, CancellationToken.None));
    }

    [Fact]
    public async Task WhenThermostatCanOnlyCool_ThenHeatingIsNotSupported()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat((uint)Thermostat.Feature.Cooling).Build());
        var thermostat = GetThermostat(session);

        // Act & Assert
        await Assert.ThrowsAsync<NotSupportedException>(() => thermostat.SetHeatingSetpointAsync(21m, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => thermostat.SetThermostatModeAsync(ThermostatMode.Heat, CancellationToken.None));
    }

    [Fact]
    public async Task WhenEndpointHasNoThermostatCluster_ThenValuesAreNullAndOperationsAreNotSupported()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(new MatterNodeBuilder(6).Endpoint(1, 0, [DeviceTypes.Thermostat]).Build());
        var thermostat = GetThermostat(session);

        // Act & Assert
        Assert.Null(thermostat.Temperature);
        Assert.Null(thermostat.ThermostatMode);
        await Assert.ThrowsAsync<NotSupportedException>(() => thermostat.SetHeatingSetpointAsync(21m, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => thermostat.SetThermostatModeAsync(ThermostatMode.Off, CancellationToken.None));
    }

    [Theory]
    [InlineData(ThermostatMode.Other)]
    [InlineData((ThermostatMode)42)]
    public async Task WhenModeCannotBeSet_ThenItIsRefusedAlsoWhileNotConnected(ThermostatMode mode)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool).Unavailable().Build());
        var thermostat = GetThermostat(session);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>("mode", () => thermostat.SetThermostatModeAsync(mode, CancellationToken.None));
    }

    [Fact]
    public async Task WhenSetpointIsOutsideTheWireRangeOrBetweenSteps_ThenItIsRefusedBeforeAnythingIsSent()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool).Build());
        var thermostat = GetThermostat(session);
        while (session.Server.Requests.Reader.TryRead(out _))
        {
            // Only requests of the setters count.
        }

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>("temperature", () => thermostat.SetHeatingSetpointAsync(400m, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>("temperature", () => thermostat.SetCoolingSetpointAsync(21.555m, CancellationToken.None));
        Assert.False(session.Server.Requests.Reader.TryRead(out _));
    }

    [Fact]
    public async Task WhenSetpointIsInvalidWhileNotConnected_ThenItIsRefusedAsInvalid()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool).Unavailable().Build());
        var thermostat = GetThermostat(session);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>("temperature", () => thermostat.SetHeatingSetpointAsync(-400m, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>("temperature", () => thermostat.SetCoolingSetpointAsync(21.555m, CancellationToken.None));
    }

    [Fact]
    public async Task WhenDeviceRejectsTheSetpoint_ThenTheWriteFailsWithItsError()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool).Build());
        var thermostat = GetThermostat(session);
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "write_attribute"
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 0, ["details"] = "ConstraintError" })
            : null;

        // Act & Assert
        await Assert.ThrowsAsync<MatterException>(() => thermostat.SetHeatingSetpointAsync(40m, CancellationToken.None));
    }

    [Fact]
    public async Task WhenThermostatIsNotConnected_ThenValuesAreNullAndOperationsSayItIsNotConnected()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateThermostat(HeatAndCool).Unavailable().Build());
        var thermostat = GetThermostat(session);

        // Assert
        Assert.Null(thermostat.Temperature);
        Assert.Null(thermostat.HeatingSetpoint);
        Assert.Null(thermostat.ThermostatMode);
        Assert.Null(thermostat.ThermostatRunningState);
        Assert.True(thermostat.SetHeatingSetpoint_IsEnabled);
        Assert.True(thermostat.SetCoolingSetpoint_IsEnabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => thermostat.SetHeatingSetpointAsync(21m, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => thermostat.SetCoolingSetpointAsync(26m, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => thermostat.SetThermostatModeAsync(ThermostatMode.Off, CancellationToken.None));
    }
}
