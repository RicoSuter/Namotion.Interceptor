using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.CommandClasses.Generated;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ValueReportTests
{
    private const int Seed = 20261203;
    private const int PayloadsPerReport = 200;
    private const int MaximumPayloadLength = 40;

    [Fact]
    public void WhenAThermostatSetpointIsReported_ThenItsTypeIsTheKeyAndItsValueADecimalWithItsUnitAndScale()
    {
        // Act
        var report = Decode(0x43, 0x03, 0x01, 0x22, 0x00, 0xD7);

        // Assert
        Assert.Equal("Thermostat Setpoint", report.Label);
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue("Setpoint Type", 1m, "Heating 1", null, true, null),
            new ZWaveReportValue("Value", 21.5m, null, "°C", false, 0)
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
        Assert.Equal("Meter", report.Label);
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue("Meter Type", 1m, "Electric meter", null, true, null),
            new ZWaveReportValue("Rate Type", 1m, "Import", null, true, null),
            new ZWaveReportValue("Meter Value", 100.0m, null, unit, false, scale),
            new ZWaveReportValue("Delta Time", 60m, null, null, false, null),
            new ZWaveReportValue("Previous Meter Value", 90.0m, null, unit, false, scale)
        ], report.GetValues());
    }

    [Fact]
    public void WhenAThermostatSetpointHasAScaleWithoutAUnit_ThenTheValueKeepsTheScale()
    {
        // Act
        var value = Decode(0x43, 0x03, 0x01, 0x3A, 0x00, 0xD7).GetValues()[1];

        // Assert
        Assert.Equal(new ZWaveReportValue("Value", 21.5m, null, null, false, 3), value);
    }

    [Theory]
    [InlineData(0x01, 1, "Heat")]
    [InlineData(0x0E, 14, null)]
    [InlineData(0x1A, 26, null)]
    public void WhenAThermostatModeIsReported_ThenItsModeHasTheLabelOfItsValue(byte mode, int number, string? text)
    {
        // Act
        var report = Decode(0x40, 0x03, mode);

        // Assert
        Assert.Equal("Thermostat Mode", report.Label);
        Assert.Equal<ZWaveReportValue>([new ZWaveReportValue("Mode", number, text, null, false, null)], report.GetValues());
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x03)]
    [InlineData(0x06)]
    public void WhenAThermostatSetpointTypeIsNotSupported_ThenItHasNoText(byte setpointType)
    {
        // Act
        var key = Decode(0x43, 0x03, setpointType, 0x22, 0x00, 0xD7).GetValues()[0];

        // Assert
        Assert.Equal(new ZWaveReportValue("Setpoint Type", setpointType, null, null, true, null), key);
    }

    [Fact]
    public void WhenAThermostatFanModeIsReserved_ThenItHasNoText()
    {
        // Act
        var value = Decode(0x44, 0x03, 0x0C).GetValues()[0];

        // Assert
        Assert.Equal(new ZWaveReportValue("Fan Mode", 12m, null, null, false, null), value);
    }

    [Fact]
    public void WhenAMeterRateTypeIsNotToBeUsed_ThenItHasNoText()
    {
        // Act
        var value = Decode(0x32, 0x02, 0x61, 0x24, 0x00, 0x00, 0x03, 0xE8).GetValues()[1];

        // Assert
        Assert.Equal(new ZWaveReportValue("Rate Type", 3m, null, null, true, null), value);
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
            new ZWaveReportValue("Fan Mode", 2m, "Auto High", null, false, null),
            new ZWaveReportValue("Off", off, null, null, false, null)
        ], report.GetValues());
    }

    [Fact]
    public void WhenAVersion1DoorLockOperationIsReported_ThenTheFieldsOfLaterVersionsHaveNoValue()
    {
        // Act
        var values = Decode(0x62, 0x03, 0xFF, 0x21, 0x00, 0xFE, 0xFE).GetValues();

        // Assert
        Assert.Equal(new ZWaveReportValue("Current Door Lock Mode", 255m, "Door Secured", null, false, null), values[0]);
        Assert.Equal(new ZWaveReportValue("Inside Door Handles Mode", 1m, null, null, false, null), values[1]);
        Assert.Equal(new ZWaveReportValue("Outside Door Handles Mode", 2m, null, null, false, null), values[2]);
        Assert.Equal(new ZWaveReportValue("Duration", null, null, null, false, null), values[^1]);
        Assert.Equal(8, values.Length);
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
            new ZWaveReportValue("Local Protection State", 2m, null, null, false, null),
            new ZWaveReportValue("RF Protection State", 1m, null, null, false, null)
        ], report.GetValues());
    }

    [Fact]
    public void WhenASwitchAllModeIsReported_ThenItHasTheLabelOfItsValue()
    {
        // Act
        var report = Decode(0x27, 0x03, 0xFF);

        // Assert
        Assert.Equal<ZWaveReportValue>([new ZWaveReportValue("Mode", 255m, "included in the all on/all off functionality", null, false, null)], report.GetValues());
    }

    [Fact]
    public void WhenAVersion1IndicatorIsReported_ThenItsValueIsTheOnlyOne()
    {
        // Act
        var report = Decode(0x87, 0x03, 0x63);

        // Assert
        Assert.Equal<ZWaveReportValue>([new ZWaveReportValue("Indicator 0 Value", 99m, null, null, false, null)], report.GetValues());
    }

    [Theory]
    [InlineData(new byte[] { 0x22, 0x00, 0xD7 }, 21.5)]
    [InlineData(new byte[] { 0x21, 0x00, 0xD7 }, 21.5)]
    [InlineData(new byte[] { 0x40, 0xFF, 0x38 }, -2.00)]
    [InlineData(new byte[] { 0x04, 0x00, 0x00, 0x01, 0x00 }, 256)]
    public void WhenAnHrvStatusIsReported_ThenItsValueIsADecimalOfTheRestOfThePayloadWithItsScale(byte[] payload, double number)
    {
        // Act
        var report = Decode([0x37, 0x02, 0x01, .. payload]);

        // Assert
        Assert.Equal("Hrv Status", report.Label);
        Assert.Equal<ZWaveReportValue>(
        [
            new ZWaveReportValue("Status Parameter", 1m, "Supply Air temperature", null, true, null),
            new ZWaveReportValue("Value", (decimal)number, null, null, false, 0)
        ], report.GetValues());
    }

    [Theory]
    [InlineData(new byte[] { 0x3A })]
    [InlineData(new byte[] { 0x3A, 0x00, 0x00, 0x00, 0x00, 0xD7 })]
    public void WhenAnHrvStatusValueHasNot1To4Bytes_ThenItHasNoNumberButKeepsItsScale(byte[] payload)
    {
        // Act
        var value = Decode([0x37, 0x02, 0x00, .. payload]).GetValues()[1];

        // Assert
        Assert.Equal(new ZWaveReportValue("Value", null, null, null, false, 3), value);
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
    public void WhenDecodingTruncatedAndRandomPayloadsOfValueReports_ThenGetValuesNeverThrowsAndKeepsItsNames()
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

            var names = expected.GetValues().Select(value => value.Name).ToList();
            var frames = Enumerable.Range(0, sample.Payload.Length)
                .Select(length => (byte[])[sample.CommandClass, sample.Command, .. sample.Payload.AsSpan(0, length)])
                .Concat(Enumerable.Range(0, PayloadsPerReport).Select(_ => CreateFrame(random, sample.CommandClass, sample.Command)));
            foreach (var frame in frames)
            {
                if (Check(frame, names) is { } failure)
                {
                    failures.Add($"{sample.TypeName} {Convert.ToHexString(frame)}: {failure}");
                }
            }
        }

        // Assert
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(20)));
    }

    private static string? Check(byte[] frame, List<string> names)
    {
        try
        {
            return ZWaveCommandDecoder.Decode(frame) is IZWaveValueReport report && !report.GetValues().Select(value => value.Name).SequenceEqual(names)
                ? "the values have other names"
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
