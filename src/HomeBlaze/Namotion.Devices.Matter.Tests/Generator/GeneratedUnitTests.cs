using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Generator;

public class GeneratedUnitTests
{
    private static JsonObject CreateNode() => new MatterNodeBuilder(5)
        .Endpoint(1, 0, [DeviceTypes.Thermostat],
            Thermostat.Id, TemperatureMeasurement.Id, TemperatureControl.Id, PowerSource.Id, IlluminanceMeasurement.Id, PressureMeasurement.Id,
            FlowMeasurement.Id, FanControl.Id, ElectricalPowerMeasurement.Id, EnergyEvse.Id, PumpConfigurationAndControl.Id)
        .Attribute(1, TemperatureMeasurement.Id, TemperatureMeasurement.Attributes.MeasuredValue, 2150)
        .Attribute(1, PowerSource.Id, PowerSource.Attributes.BatPercentRemaining, 200)
        .Attribute(1, IlluminanceMeasurement.Id, IlluminanceMeasurement.Attributes.MeasuredValue, 40001)
        .Attribute(1, PressureMeasurement.Id, PressureMeasurement.Attributes.MeasuredValue, 1013)
        .Attribute(1, FlowMeasurement.Id, FlowMeasurement.Attributes.MeasuredValue, 25)
        .Attribute(1, Thermostat.Id, Thermostat.Attributes.LocalTemperatureCalibration, -15)
        .Attribute(1, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.ActivePower, -1234567)
        .Build();

    private static T GetCluster<T>(MatterTestSession session, uint clusterId) where T : MatterCluster
        => (T)session.Controller.Nodes[5].Devices[1].Clusters[clusterId];

    private static async Task<JsonNode?> ReadWrittenValueAsync(MatterTestSession session, string attributePath)
    {
        var arguments = (await session.Server.ReadRequestAsync("write_attribute"))["args"]!;
        Assert.Equal(attributePath, arguments["attribute_path"]!.GetValue<string>());
        return arguments["value"];
    }

    private static async Task<JsonObject> ReadPayloadAsync(MatterTestSession session, string commandName)
    {
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal(commandName, arguments["command_name"]!.GetValue<string>());
        return arguments["payload"]!.AsObject();
    }

    [Fact]
    public async Task WhenConvertedAttributesAreReported_ThenTheyAreInHomeBlazeUnits()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateNode());

        // Assert
        var temperature = GetCluster<TemperatureMeasurementCluster>(session, TemperatureMeasurement.Id).MeasuredValue;
        Assert.Equal("21.5", temperature?.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(1m, GetCluster<PowerSourceCluster>(session, PowerSource.Id).BatPercentRemaining);
        Assert.Equal(10000m, GetCluster<IlluminanceMeasurementCluster>(session, IlluminanceMeasurement.Id).MeasuredValue);
        Assert.Equal(2500m, GetCluster<FlowMeasurementCluster>(session, FlowMeasurement.Id).MeasuredValue);
        Assert.Equal(-1.5m, GetCluster<ThermostatCluster>(session, Thermostat.Id).LocalTemperatureCalibration);
        Assert.Equal((short)1013, GetCluster<PressureMeasurementCluster>(session, PressureMeasurement.Id).MeasuredValue);
        Assert.Equal(-1234.567m, GetCluster<ElectricalPowerMeasurementCluster>(session, ElectricalPowerMeasurement.Id).ActivePower);
    }

    [Fact]
    public async Task WhenConvertedValueIsReported_ThenItHasNoTrailingZeros()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());

        // Act
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(5, "1/47/12", 48));
        await session.SendAndWaitAsync("attribute_updated", new JsonArray(5, "1/1024/0", 3011));

        // Assert
        Assert.Equal("0.24", GetCluster<PowerSourceCluster>(session, PowerSource.Id).BatPercentRemaining?.ToString(CultureInfo.InvariantCulture));
        Assert.Equal("2", GetCluster<IlluminanceMeasurementCluster>(session, IlluminanceMeasurement.Id).MeasuredValue?.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task WhenConvertedAttributeIsWritten_ThenItsWireValueIsSent()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var thermostat = GetCluster<ThermostatCluster>(session, Thermostat.Id);
        var fanControl = GetCluster<FanControlCluster>(session, FanControl.Id);

        // Act
        await thermostat.SetOccupiedHeatingSetpointAsync(21.5m);
        var setpoint = await ReadWrittenValueAsync(session, "1/513/18");
        await fanControl.SetPercentSettingAsync(0.42m);
        var percent = await ReadWrittenValueAsync(session, "1/514/2");
        await GetCluster<EnergyEvseCluster>(session, EnergyEvse.Id).SetUserMaximumChargeCurrentAsync(16.5m);
        var current = await ReadWrittenValueAsync(session, "1/153/9");

        // Assert
        Assert.Equal(2150, setpoint!.GetValue<int>());
        Assert.Equal(42, percent!.GetValue<int>());
        Assert.Equal(16500, current!.GetValue<long>());
    }

    [Fact]
    public void WhenWritableAttributeHasAFactorOfOne_ThenItsSetterKeepsTheIntegerType()
    {
        // Act
        var parameter = typeof(PumpConfigurationAndControlCluster).GetMethod(nameof(PumpConfigurationAndControlCluster.SetLifetimeRunningHoursAsync))!.GetParameters()[0];

        // Assert
        Assert.Equal(typeof(uint?), parameter.ParameterType);
    }

    [Fact]
    public async Task WhenNullIsWrittenToAConvertedAttribute_ThenNullIsSent()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var fanControl = GetCluster<FanControlCluster>(session, FanControl.Id);

        // Act
        await fanControl.SetPercentSettingAsync(null);

        // Assert
        Assert.Null(await ReadWrittenValueAsync(session, "1/514/2"));
    }

    [Fact]
    public async Task WhenWrittenValueIsOffTheWireStep_ThenTheWriteFailsNamingTheValue()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var thermostat = GetCluster<ThermostatCluster>(session, Thermostat.Id);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => thermostat.SetOccupiedHeatingSetpointAsync(21.555m));
        Assert.Equal("value", exception.ParamName);
        Assert.StartsWith("The value must be a multiple of 0.01.", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(327.68)]
    [InlineData(-327.69)]
    public async Task WhenWrittenValueIsOutsideTheWireRange_ThenTheWriteFailsWithTheRangeInHomeBlazeUnits(double value)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var thermostat = GetCluster<ThermostatCluster>(session, Thermostat.Id);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => thermostat.SetOccupiedHeatingSetpointAsync((decimal)value));
        Assert.Equal("value", exception.ParamName);
        Assert.StartsWith("The value must be from -327.68 to 327.67.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenUnsignedWrittenValueIsNegative_ThenTheWriteFails()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var fanControl = GetCluster<FanControlCluster>(session, FanControl.Id);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fanControl.SetPercentSettingAsync(-0.01m));
        Assert.Equal("value", exception.ParamName);
        Assert.StartsWith("The value must be from 0 to 2.55.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenCommandFieldIsConverted_ThenItsParameterTakesTheHomeBlazeUnit()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var thermostat = GetCluster<ThermostatCluster>(session, Thermostat.Id);
        var temperatureControl = GetCluster<TemperatureControlCluster>(session, TemperatureControl.Id);

        // Act
        await thermostat.SetpointRaiseLowerAsync(Thermostat.SetpointRaiseLowerModeEnum.Heat, -1.5m);
        var raiseLower = await ReadPayloadAsync(session, "setpointRaiseLower");
        await temperatureControl.SetTemperatureAsync(55.5m, null);
        var setTemperature = await ReadPayloadAsync(session, "setTemperature");

        // Assert
        Assert.Equal(-15, raiseLower["amount"]!.GetValue<int>());
        Assert.Equal(5550, setTemperature["targetTemperature"]!.GetValue<int>());
        var parameter = typeof(ThermostatCluster).GetMethod(nameof(ThermostatCluster.SetpointRaiseLowerAsync))!.GetParameters()[1];
        Assert.Equal(typeof(decimal), parameter.ParameterType);
        Assert.Equal(StateUnit.DegreeCelsius, parameter.GetCustomAttribute<OperationParameterAttribute>()!.Unit);
    }

    [Fact]
    public async Task WhenConvertedParameterIsOffTheWireStep_ThenTheCommandFailsNamingTheParameter()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var thermostat = GetCluster<ThermostatCluster>(session, Thermostat.Id);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => thermostat.SetpointRaiseLowerAsync(Thermostat.SetpointRaiseLowerModeEnum.Heat, 0.05m));
        Assert.Equal("amount", exception.ParamName);
    }
}
