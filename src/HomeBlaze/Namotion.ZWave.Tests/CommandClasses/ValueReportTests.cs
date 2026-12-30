using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.CommandClasses.Generated;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ValueReportTests
{
    private const int Seed = 20261203;
    private const int PayloadsPerReport = 200;
    private const int MaximumPayloadLength = 40;

    [Theory]
    [InlineData(0x22, "°C", 0)]
    [InlineData(0x2A, "°F", 1)]
    [InlineData(0x3A, null, 3)]
    public void WhenAThermostatSetpointIsReported_ThenItsTypeIsTheKeyAndItsValueADecimalWithItsScaleAndTheUnitOfAKnownScale(byte properties, string? unit, int scale)
    {
        // Act
        var report = Decode(0x43, 0x03, 0x01, properties, 0x00, 0xD7);

        // Assert
        Assert.Equal("ThermostatSetpoint", report.Id);
        Assert.Equal("Thermostat Setpoint", report.Label);
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = 1m, Text = "Heating 1", TextId = "Heating1", IsKey = true },
            new ZWaveReportValue { Id = "Value", Label = "Value", Number = 21.5m, Unit = unit, Scale = scale }
        ], report.GetValues());
    }

    [Theory]
    [InlineData(0x24, 0, "kWh")]
    [InlineData(0x34, 2, "W")]
    public void WhenAMeterIsReported_ThenItsTypeAndRateTypeAreKeysAndItsValuesHaveTheirUnitAndScale(byte properties, int scale, string unit)
    {
        // Act
        var report = Decode(0x32, 0x02, 0x21, properties, 0x00, 0x00, 0x03, 0xE8, 0x00, 0x3C, 0x00, 0x00, 0x03, 0x84, 0x00);

        // Assert
        Assert.Equal("Meter", report.Id);
        Assert.Equal("Meter", report.Label);
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "MeterType", Label = "Meter Type", Number = 1m, Text = "Electric meter", TextId = "ElectricMeter", IsKey = true },
            new ZWaveReportValue { Id = "RateType", Label = "Rate Type", Number = 1m, Text = "Import", TextId = "Import", IsKey = true },
            new ZWaveReportValue { Id = "MeterValue", Label = "Meter Value", Number = 100.0m, Unit = unit, Scale = scale },
            new ZWaveReportValue { Id = "DeltaTime", Label = "Delta Time", Number = 60m },
            new ZWaveReportValue { Id = "PreviousMeterValue", Label = "Previous Meter Value", Number = 90.0m, Unit = unit, Scale = scale }
        ], report.GetValues());
    }

    [Fact]
    public void WhenAMeterReportsRateTypeZero_ThenTheReportHasItsValuesAndTheRateTypeHasNoText()
    {
        // Act
        var report = Decode(0x32, 0x02, 0x01, 0x24, 0x00, 0x00, 0x03, 0xE8, 0x00, 0x3C, 0x00, 0x00, 0x03, 0x84, 0x00);

        // Assert
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "MeterType", Label = "Meter Type", Number = 1m, Text = "Electric meter", TextId = "ElectricMeter", IsKey = true },
            new ZWaveReportValue { Id = "RateType", Label = "Rate Type", Number = 0m, IsKey = true },
            new ZWaveReportValue { Id = "MeterValue", Label = "Meter Value", Number = 100.0m, Unit = "kWh", Scale = 0 },
            new ZWaveReportValue { Id = "DeltaTime", Label = "Delta Time", Number = 60m },
            new ZWaveReportValue { Id = "PreviousMeterValue", Label = "Previous Meter Value", Number = 90.0m, Unit = "kWh", Scale = 0 }
        ], report.GetValues());
    }

    [Theory]
    [InlineData(0x01, 1, "Heat", "Heat")]
    [InlineData(0x0E, 14, null, null)]
    public void WhenAThermostatModeIsReported_ThenItsModeHasTheLabelAndMemberNameOfItsValue(byte mode, int number, string? text, string? textId)
    {
        // Act
        var report = Decode(0x40, 0x03, mode);

        // Assert
        Assert.Equal("Thermostat Mode", report.Label);
        Assert.Equal<ZWaveReportValue>([new ZWaveReportValue { Id = "Mode", Label = "Mode", Number = number, Text = text, TextId = textId }], report.GetValues());
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x03)]
    public void WhenAThermostatSetpointTypeIsAPlaceholder_ThenTheReportHasNoValues(byte setpointType)
    {
        // Act
        var report = Decode(0x43, 0x03, setpointType, 0x22, 0x00, 0xD7);

        // Assert
        Assert.Empty(report.GetValues());
    }

    [Fact]
    public void WhenAThermostatSetpointTypeIsNoMemberOfItsEnum_ThenTheReportHasValuesWithoutTextForIt()
    {
        // Arrange
        IZWaveValueReport report = new ThermostatSetpointReport { SetpointType = (ThermostatSetpointSetpointType)0x1F, Scale = 0, Precision = 1, Value = new byte[] { 0x00, 0xD7 } };

        // Act
        var values = report.GetValues();

        // Assert
        Assert.Equal(new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = 0x1F, IsKey = true }, values[0]);
        Assert.Equal(21.5m, values[1].Number);
    }

    [Fact]
    public void WhenAHumidityControlSetpointTypeIsTheReservedGapBeforeItsFirstType_ThenTheReportHasNoValues()
    {
        // Act
        var report = Decode(0x64, 0x03, 0x00, 0x01, 0x2D);

        // Assert
        Assert.Empty(report.GetValues());
    }

    [Fact]
    public void WhenAHumidityControlSetpointTypeIsAboveItsHighestType_ThenTheReportHasValuesWithoutTextForIt()
    {
        // Act
        var report = Decode(0x64, 0x03, 0x0F, 0x01, 0x2D);

        // Assert
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = 15m, IsKey = true },
            new ZWaveReportValue { Id = "Value", Label = "Value", Number = 45m, Unit = "%", Scale = 0 }
        ], report.GetValues());
    }

    [Fact]
    public void WhenAColorSwitchReportsComponentZero_ThenTheReportHasValuesKeyedByWarmWhite()
    {
        // Act
        var report = Decode(0x33, 0x04, 0x00, 0x80);

        // Assert
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "ColorComponentId", Label = "Color Component ID", Number = 0m, Text = "Warm White", TextId = "WarmWhite", IsKey = true },
            new ZWaveReportValue { Id = "CurrentValue", Label = "Current Value", Number = 128m },
            new ZWaveReportValue { Id = "TargetValue", Label = "Target Value" }
        ], report.GetValues());
    }

    [Theory]
    [InlineData(0x82, 1)]
    [InlineData(0x02, 0)]
    public void WhenAThermostatFanModeIsReported_ThenItsFlagIsOneOrZero(byte payload, int off)
    {
        // Act
        var report = Decode(0x44, 0x03, payload);

        // Assert
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "FanMode", Label = "Fan Mode", Number = 2m, Text = "Auto High", TextId = "AutoHigh" },
            new ZWaveReportValue { Id = "Off", Label = "Off", Number = off }
        ], report.GetValues());
    }

    [Fact]
    public void WhenAVersion1DoorLockOperationIsReported_ThenTheFieldsOfLaterVersionsHaveNoValue()
    {
        // Act
        var values = Decode(0x62, 0x03, 0xFF, 0x21, 0x00, 0xFE, 0xFE).GetValues();

        // Assert
        Assert.Equal(new ZWaveReportValue { Id = "CurrentDoorLockMode", Label = "Current Door Lock Mode", Number = 255m, Text = "Door Secured", TextId = "DoorSecured" }, values[0]);
        Assert.Equal(new ZWaveReportValue { Id = "InsideDoorHandlesMode", Label = "Inside Door Handles Mode", Number = 1m }, values[1]);
        Assert.Equal(new ZWaveReportValue { Id = "OutsideDoorHandlesMode", Label = "Outside Door Handles Mode", Number = 2m }, values[2]);
        Assert.Equal(new ZWaveReportValue { Id = "TargetDoorLockMode", Label = "Target Door Lock Mode" }, values[^1]);
        Assert.Equal(7, values.Length);
    }

    [Fact]
    public void WhenAProtectionIsReported_ThenItsStatesAreNumbers()
    {
        // Act
        var report = Decode(0x75, 0x03, 0x02, 0x01);

        // Assert
        Assert.Equal("Protection", report.Label);
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "LocalProtectionState", Label = "Local Protection State", Number = 2m },
            new ZWaveReportValue { Id = "RfProtectionState", Label = "RF Protection State", Number = 1m }
        ], report.GetValues());
    }

    [Fact]
    public void WhenASwitchAllModeIsReported_ThenItHasTheLabelAndMemberNameOfItsValue()
    {
        // Act
        var report = Decode(0x27, 0x03, 0xFF);

        // Assert
        Assert.Equal<ZWaveReportValue>([new ZWaveReportValue { Id = "Mode", Label = "Mode", Number = 255m, Text = "included in the all on/all off functionality", TextId = "IncludedInTheAllOnAllOffFunctionality" }], report.GetValues());
    }

    [Fact]
    public void WhenAVersion1IndicatorIsReported_ThenItsValueIsTheOnlyOne()
    {
        // Act
        var report = Decode(0x87, 0x03, 0x63);

        // Assert
        Assert.Equal<ZWaveReportValue>([new ZWaveReportValue { Id = "Indicator0Value", Label = "Indicator 0 Value", Number = 99m }], report.GetValues());
    }

    [Fact]
    public void WhenAHumidityControlSetpointIsReported_ThenItsTypeHasTheValueOfItsKeyInTheDefinitions()
    {
        // Act
        var report = Decode(0x64, 0x03, 0x01, 0x01, 0x2D);

        // Assert
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "SetpointType", Label = "Setpoint Type", Number = 1m, Text = "Humidifier", TextId = "Humidifier", IsKey = true },
            new ZWaveReportValue { Id = "Value", Label = "Value", Number = 45m, Unit = "%", Scale = 0 }
        ], report.GetValues());
    }

    [Theory]
    [InlineData(new byte[] { 0x22, 0x00, 0xD7 }, 21.5)]
    [InlineData(new byte[] { 0x21, 0xD7, 0x00 }, -4.1)]
    [InlineData(new byte[] { 0x42, 0xFF, 0x38 }, -2.00)]
    [InlineData(new byte[] { 0x04, 0x00, 0x00, 0x01, 0x00 }, 256)]
    public void WhenAnHrvStatusIsReported_ThenItsValueIsADecimalOfItsSizeWithItsScale(byte[] payload, double number)
    {
        // Act
        var report = Decode([0x37, 0x02, 0x01, .. payload]);

        // Assert
        Assert.Equal("HrvStatus", report.Id);
        Assert.Equal("Hrv Status", report.Label);
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue { Id = "StatusParameter", Label = "Status Parameter", Number = 1m, Text = "Supply Air temperature", TextId = "SupplyAirTemperature", IsKey = true },
            new ZWaveReportValue { Id = "Value", Label = "Value", Number = (decimal)number, Scale = 0 }
        ], report.GetValues());
    }

    [Theory]
    [InlineData(new byte[] { 0x3A })]
    [InlineData(new byte[] { 0x3D, 0x00, 0x00, 0x00, 0x00, 0xD7 })]
    public void WhenAnHrvStatusValueIsShorterThanItsSizeOrNot1To4Bytes_ThenItHasNoNumberButKeepsItsScale(byte[] payload)
    {
        // Act
        var value = Decode([0x37, 0x02, 0x00, .. payload]).GetValues()[1];

        // Assert
        Assert.Equal(new ZWaveReportValue { Id = "Value", Label = "Value", Scale = 3 }, value);
    }

    [Fact]
    public void WhenAReportOfALeftOutCommandClassIsDecoded_ThenItIsNoValueReport()
    {
        // Act
        var command = ZWaveCommandDecoder.Decode([0x86, 0x12, 0x03, 0x04, 0x36, 0x01, 0x02]);

        // Assert
        Assert.IsType<VersionReport>(command);
        Assert.IsNotAssignableFrom<IZWaveValueReport>(command);
    }

    [Fact]
    public void WhenDecodingTruncatedAndRandomPayloadsOfValueReports_ThenGetValuesNeverThrowsAndGivesItsIdsOrNone()
    {
        // Arrange
        var random = new Random(Seed);
        var failures = new List<string>();

        // Act
        foreach (var sample in ZWaveCommandSamples.All)
        {
            if (ZWaveCommandDecoder.Decode([sample.CommandClass, sample.Command, .. sample.Payload]) is not IZWaveValueReport expected)
            {
                continue;
            }

            var ids = expected.GetValues().Select(value => value.Id).ToList();
            var frames = Enumerable.Range(0, sample.Payload.Length)
                .Select(length => (byte[])[sample.CommandClass, sample.Command, .. sample.Payload.AsSpan(0, length)])
                .Concat(Enumerable.Range(0, PayloadsPerReport).Select(_ => CreateFrame(random, sample.CommandClass, sample.Command)));
            foreach (var frame in frames)
            {
                if (Check(frame, ids) is { } failure)
                {
                    failures.Add($"{sample.TypeName} {Convert.ToHexString(frame)}: {failure}");
                }
            }
        }

        // Assert
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(20)));
    }

    private static string? Check(byte[] frame, List<string> ids)
    {
        try
        {
            return ZWaveCommandDecoder.Decode(frame) is IZWaveValueReport report && report.GetValues() is { IsEmpty: false } values && !values.Select(value => value.Id).SequenceEqual(ids)
                ? "the values have other ids"
                : null;
        }
        catch (Exception exception)
        {
            return $"threw {exception.GetType().Name}: {exception.Message}";
        }
    }

    private static IZWaveValueReport Decode(params byte[] frame)
        => Assert.IsAssignableFrom<IZWaveValueReport>(ZWaveCommandDecoder.Decode(frame));

    private static byte[] CreateFrame(Random random, byte commandClass, byte command)
    {
        var frame = new byte[2 + random.Next(MaximumPayloadLength + 1)];
        random.NextBytes(frame);
        frame[0] = commandClass;
        frame[1] = command;
        return frame;
    }
}
