using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Generator;
using Namotion.Devices.Matter.Generator.States;
using Namotion.Matter.Clusters;
using Namotion.Matter.Generator;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Generator;

public class GeneratedUnitTests
{
    private static void Generate(StateLists states) => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), OperationLists.LoadBuiltIn(), states);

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

    [Fact]
    public void WhenAttributeHasAFactorOfOne_ThenItKeepsItsIntegerTypeAndGetsTheUnit()
    {
        // Act
        var property = typeof(Clusters.PressureMeasurementCluster).GetProperty(nameof(Clusters.PressureMeasurementCluster.MeasuredValue))!;

        // Assert
        Assert.Equal(typeof(short?), property.PropertyType);
        Assert.Equal(StateUnit.Hectopascal, property.GetCustomAttribute<StateAttribute>()!.Unit);
    }

    [Theory]
    [InlineData("NoSuchCluster.MeasuredValue")]
    [InlineData("OnOff.NoSuchAttribute")]
    [InlineData("Thermostat.SetpointRaiseLower.NoSuchField")]
    [InlineData("Thermostat.NoSuchCommand.Amount")]
    public void WhenScaleNamesNoAttributeOrField_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.Percent } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Contains($"'{entry}'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenScaleIsOnAnAttributeWithASemanticUnit_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            SemanticUnits = new Dictionary<string, UnitScale> { ["temperature"] = new() { Unit = StateUnit.DegreeCelsius, Factor = 0.01m } },
            Scales = new Dictionary<string, UnitScale> { ["TemperatureMeasurement.MeasuredValue"] = new() { Unit = StateUnit.DegreeCelsius, Factor = 0.01m } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'TemperatureMeasurement.MeasuredValue' is of the type 'temperature', which has a semantic unit.", exception.Message);
    }

    [Theory]
    [InlineData("BasicInformation.VendorName")]
    [InlineData("OnOff.OnOff")]
    [InlineData("OnOff.StartUpOnOff")]
    [InlineData("GeneralDiagnostics.UpTime")]
    public void WhenScaleIsOnATypeThatIsNoConvertibleInteger_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.Percent } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Contains("which is not a signed integer or an unsigned integer of up to 32 bits", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.3")]
    [InlineData("2.5")]
    [InlineData("0")]
    [InlineData("-0.01")]
    public void WhenFactorIsNeitherAnIntegerNorItsInverse_ThenGenerationFails(string factor)
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["LevelControl.OnLevel"] = new() { Unit = StateUnit.Percent, Factor = decimal.Parse(factor, CultureInfo.InvariantCulture) } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Contains("which is neither an integer nor 1 divided by an integer", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenConversionIsUnknown_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["IlluminanceMeasurement.MeasuredValue"] = new() { Unit = StateUnit.Lux, Conversion = "Log" } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'IlluminanceMeasurement.MeasuredValue' has the unknown conversion 'Log'.", exception.Message);
    }

    [Fact]
    public void WhenConversionHasAFactor_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["IlluminanceMeasurement.MeasuredValue"] = new() { Unit = StateUnit.Lux, Factor = 0.01m, Conversion = UnitRules.LogLux } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'IlluminanceMeasurement.MeasuredValue' has both a factor and a conversion.", exception.Message);
    }

    [Theory]
    [InlineData("LevelControl.OnLevel")]
    [InlineData("LevelControl.MoveToLevel.Level")]
    public void WhenConversionIsOnAWrittenValue_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.Lux, Conversion = UnitRules.LogLux } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The scale '{entry}' converts {entry} with LogLux, which applies to attributes that are not writable only.", exception.Message);
    }

    [Theory]
    [InlineData("LevelControl.OnLevel")]
    [InlineData("LevelControl.MoveToLevel.Level")]
    public void WhenIntegerFactorIsOnAWrittenValue_ThenGenerationFails(string entry)
    {
        // Arrange
        var states = new StateLists { Scales = new Dictionary<string, UnitScale> { [entry] = new() { Unit = StateUnit.LiterPerHour, Factor = 100 } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal($"The scale '{entry}' multiplies {entry} by 100, which applies to attributes that are not writable only.", exception.Message);
    }

    [Fact]
    public void WhenLogLuxIsOnAnotherWireTypeThanUInt16_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["LevelControl.CurrentLevel"] = new() { Unit = StateUnit.Lux, Conversion = UnitRules.LogLux } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The scale 'LevelControl.CurrentLevel' converts LevelControl.CurrentLevel with LogLux, which needs the wire type uint16, not 'uint8'.", exception.Message);
    }

    [Fact]
    public void WhenScaleNamesAFieldWithoutParameter_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["ScenesManagement.AddScene.SceneId"] = new() { Unit = StateUnit.Percent, Factor = 0.01m } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal(
            "The scale 'ScenesManagement.AddScene.SceneId' names a field of a command that has only the method that takes its payload class, which stays in specification units.",
            exception.Message);
    }

    [Fact]
    public void WhenWrittenConvertedValueHasANarrowWireType_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists
        {
            Scales = new Dictionary<string, UnitScale> { ["PumpConfigurationAndControl.LifetimeRunningHours"] = new() { Unit = StateUnit.Hour, Factor = 0.01m } }
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal(
            "The scale 'PumpConfigurationAndControl.LifetimeRunningHours' converts PumpConfigurationAndControl.LifetimeRunningHours, which is written and of the type 'uint24', whose range is narrower than its C# type.",
            exception.Message);
    }

    [Fact]
    public void WhenSemanticUnitMatchesNothing_ThenGenerationFails()
    {
        // Arrange
        var states = new StateLists { SemanticUnits = new Dictionary<string, UnitScale> { ["energy-mVAh"] = new() { Unit = StateUnit.VoltAmpereHour, Factor = 0.001m } } };

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => Generate(states));
        Assert.Equal("The semantic unit 'energy-mVAh' matches no attribute or command field.", exception.Message);
    }
}
