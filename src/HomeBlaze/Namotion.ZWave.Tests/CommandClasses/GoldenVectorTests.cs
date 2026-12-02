using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

/// <summary>
/// Byte vectors written by hand from the Z-Wave specification and the behavior of zwave-js, never from the generator.
/// </summary>
public class GoldenVectorTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhenEncodingAWakeUpIntervalSet_ThenTheIntervalTakesThreeBytesBeforeTheNode(byte version)
    {
        // Arrange
        var set = new WakeUpIntervalSet { Seconds = 3600, NodeId = 1 };

        // Act
        var bytes = set.Encode(version);

        // Assert
        Assert.Equal(new byte[] { 0x84, 0x04, 0x00, 0x0E, 0x10, 0x01 }, bytes);
    }

    [Fact]
    public void WhenDecodingAWakeUpIntervalReport_ThenTheIntervalAndNodeAreRead()
    {
        // Arrange
        byte[] frame = [0x84, 0x06, 0x01, 0x51, 0x80, 0x01];

        // Act
        var report = Assert.IsType<WakeUpIntervalReport>(ZWaveCommandDecoder.Decode(frame));

        // Assert
        Assert.Equal(86400u, report.Seconds);
        Assert.Equal((byte)1, report.NodeId);
        Assert.Equal(frame, report.Encode(2));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void WhenDecodingAManufacturerSpecificReport_ThenTheThreeIdsAreRead(byte version)
    {
        // Arrange
        byte[] frame = [0x72, 0x05, 0x00, 0x86, 0x01, 0x02, 0x00, 0x64];

        // Act
        var report = Assert.IsType<ManufacturerSpecificReport>(ZWaveCommandDecoder.Decode(frame));

        // Assert
        Assert.Equal((0x0086, 0x0102, 0x0064), (report.ManufacturerId, report.ProductTypeId, report.ProductId));
        Assert.Equal(frame, report.Encode(version));
    }

    [Theory]
    [InlineData(1, new byte[] { 0x6C, 0x01, 0x85, 0x03, 0x25, 0x01, 0xFF }, new byte[] { 0x6C, 0x02, 0x05, 0xFF, 0x00 })]
    [InlineData(2, new byte[] { 0x6C, 0x01, 0x85, 0x03, 0x25, 0x01, 0xFF }, new byte[] { 0x6C, 0x02, 0x05, 0xFF, 0x00 })]
    [InlineData(2, new byte[] { 0x6C, 0x01, 0x3F, 0x03, 0x25, 0x01, 0xFF }, new byte[] { 0x6C, 0x02, 0x3F, 0xFF, 0x00 })]
    [InlineData(2, new byte[] { 0x6C, 0x01, 0x05, 0x02, 0xEE, 0x01 }, new byte[] { 0x6C, 0x02, 0x05, 0x00, 0x00 })]
    public void WhenAnsweringASupervisedCommand_ThenTheReportHasTheSessionStatusAndNoDuration(byte version, byte[] frame, byte[] expected)
    {
        // Arrange
        var answer = ZWaveEncapsulation.CreateSupervisionAnswers(ZWaveEncapsulation.Decode(frame)).Single();

        // Act
        var bytes = answer.Report.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData("7105000000FF0616810142", 2, "7105000000FF06160101")]
    [InlineData("320221740000012C003C0000010000", 1, "320201740000012C")]
    [InlineData("3204FF8F02A0A1", 3, "32049F0F")]
    [InlineData("4D01110133", 1, "4D01110033")]
    public void WhenAnOlderVersionHasAnIntegerInPlaceOfTheFields_ThenOnlyTheFieldOfItsValueIsWritten(string frame, byte version, string expected)
    {
        // Arrange
        var command = ZWaveCommandDecoder.Decode(Convert.FromHexString(frame));

        // Act
        var bytes = command.Encode(version);

        // Assert
        Assert.IsNotType<UnknownCommand>(command);
        Assert.Equal(expected, Convert.ToHexString(bytes));
    }

    [Fact]
    public void WhenEncodingAVersion1MeterReport_ThenTheRateTypeIsNotWritten()
    {
        // Arrange
        var report = new MeterReport
        {
            MeterType = MeterType.ElectricMeter,
            RateType = MeterReportRateType.Import,
            ScaleBit2 = false,
            ScaleBits10 = 0,
            Precision = 0,
            MeterValue = new byte[] { 0x05 }
        };

        // Act
        var bytes = report.Encode(1);

        // Assert
        Assert.Equal(new byte[] { 0x32, 0x02, 0x01, 0x01, 0x05 }, bytes);
    }

    [Fact]
    public void WhenDecodingAMultiChannelEndPointReport_ThenTheFlagsAndCountsAreRead()
    {
        // Arrange
        byte[] version3 = [0x60, 0x08, 0xC0, 0x03];
        byte[] version4 = [0x60, 0x08, 0x40, 0x05, 0x01];

        // Act
        var dynamic = Assert.IsType<MultiChannelEndPointReport>(ZWaveCommandDecoder.Decode(version3));
        var aggregated = Assert.IsType<MultiChannelEndPointReport>(ZWaveCommandDecoder.Decode(version4));

        // Assert
        Assert.Equal((true, true, (byte)3, (byte?)null), (dynamic.Dynamic, dynamic.Identical, dynamic.IndividualEndPoints, dynamic.AggregatedEndPoints));
        Assert.Equal((false, true, (byte)5, (byte?)1), (aggregated.Dynamic, aggregated.Identical, aggregated.IndividualEndPoints, aggregated.AggregatedEndPoints));
        Assert.Equal(version3, dynamic.Encode(3));
        Assert.Equal(version4, aggregated.Encode(4));
        Assert.Equal(new byte[] { 0x60, 0x08, 0x40, 0x05 }, aggregated.Encode(3));
    }

    [Fact]
    public void WhenDecodingAMultiChannelCapabilityReport_ThenTheEndpointClassesAndCommandClassesAreRead()
    {
        // Arrange
        byte[] frame = [0x60, 0x0A, 0x82, 0x10, 0x01, 0x5E, 0x25, 0x27, 0xEF, 0x20];

        // Act
        var report = Assert.IsType<MultiChannelCapabilityReport>(ZWaveCommandDecoder.Decode(frame));

        // Assert
        Assert.Equal(((byte)2, true, (byte)0x10, (byte)0x01), (report.EndPoint, report.Dynamic, report.GenericDeviceClass, report.SpecificDeviceClass));
        Assert.Equal<ZWaveCommandClassId>([ZWaveCommandClassId.ZWavePlusInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.SwitchAll], report.CommandClasses.Supported);
        Assert.Equal<ZWaveCommandClassId>([ZWaveCommandClassId.Basic], report.CommandClasses.Controlled);
        Assert.Equal(frame, report.Encode(4));
    }

    [Theory]
    [InlineData(1, new byte[] { 0x31, 0x04 })]
    [InlineData(4, new byte[] { 0x31, 0x04 })]
    [InlineData(5, new byte[] { 0x31, 0x04, 0x01, 0x08 })]
    [InlineData(11, new byte[] { 0x31, 0x04, 0x01, 0x08 })]
    public void WhenEncodingAMultilevelSensorGet_ThenTheTypeAndScaleFollowFromVersion5(byte version, byte[] expected)
    {
        // Arrange
        var get = new SensorMultilevelGet { SensorType = SensorMultilevelSensorType.Temperature, Scale = 1 };

        // Act
        var bytes = get.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData(1, new byte[] { 0x71, 0x04, 0x00 })]
    [InlineData(2, new byte[] { 0x71, 0x04, 0x00, 0x06 })]
    [InlineData(3, new byte[] { 0x71, 0x04, 0x00, 0x06, 0x16 })]
    [InlineData(8, new byte[] { 0x71, 0x04, 0x00, 0x06, 0x16 })]
    public void WhenEncodingANotificationGet_ThenEachVersionAddsItsByte(byte version, byte[] expected)
    {
        // Arrange
        var get = new NotificationGet { V1AlarmType = 0, NotificationType = NotificationType.AccessControl, Event = 0x16 };

        // Act
        var bytes = get.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void WhenEncodingAVersion1AlarmGet_ThenOnlyTheAlarmTypeIsSent()
    {
        // Arrange
        var get = new NotificationGet { V1AlarmType = 0x15 };

        // Act
        var bytes = get.Encode(1);

        // Assert
        Assert.Equal(new byte[] { 0x71, 0x04, 0x15 }, bytes);
    }

    [Theory]
    [InlineData(1, new byte[] { 0x32, 0x01 })]
    [InlineData(2, new byte[] { 0x32, 0x01, 0x10 })]
    [InlineData(3, new byte[] { 0x32, 0x01, 0x10 })]
    [InlineData(4, new byte[] { 0x32, 0x01, 0x90 })]
    public void WhenEncodingAMeterGet_ThenTheScaleAndRateTypeFollowTheVersion(byte version, byte[] expected)
    {
        // Arrange
        var get = new MeterGet { Scale = 2, RateType = MeterGetRateType.Export };

        // Act
        var bytes = get.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void WhenEncodingAMeterGetForAnExtendedScale_ThenTheScaleBitsAre7AndScale2Follows()
    {
        // Arrange
        var get = new MeterGet { Scale = 7, RateType = MeterGetRateType.Import, Scale2 = 1 };

        // Act
        var bytes = get.Encode(4);

        // Assert
        Assert.Equal(new byte[] { 0x32, 0x01, 0x78, 0x01 }, bytes);
    }

    [Theory]
    [InlineData(1, new byte[] { 0x26, 0x01, 0x63 })]
    [InlineData(2, new byte[] { 0x26, 0x01, 0x63, 0x05 })]
    [InlineData(4, new byte[] { 0x26, 0x01, 0x63, 0x05 })]
    public void WhenEncodingAMultilevelSwitchSetWithDuration_ThenTheDurationFollowsFromVersion2(byte version, byte[] expected)
    {
        // Arrange
        var set = new SwitchMultilevelSet { Value = 0x63, Duration = 0x05 };

        // Act
        var bytes = set.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData(new byte[] { 0x26, 0x04, 0x60, 0x32 }, SwitchMultilevelUpDown.Down, true, null, null)]
    [InlineData(new byte[] { 0x26, 0x04, 0x00, 0x00, 0xFF }, SwitchMultilevelUpDown.Up, false, (byte)0xFF, null)]
    [InlineData(new byte[] { 0x26, 0x04, 0xE0, 0x32, 0x05, 0x0A }, SwitchMultilevelUpDown.None, true, (byte)0x05, (byte)0x0A)]
    public void WhenDecodingAMultilevelSwitchStartLevelChange_ThenTheDirectionAndLaterParametersAreRead(
        byte[] frame, SwitchMultilevelUpDown direction, bool ignoreStartLevel, byte? duration, byte? stepSize)
    {
        // Act
        var change = Assert.IsType<SwitchMultilevelStartLevelChange>(ZWaveCommandDecoder.Decode(frame));

        // Assert
        Assert.Equal((direction, ignoreStartLevel, duration, stepSize), (change.UpDown, change.IgnoreStartLevel, change.DimmingDuration, change.StepSize));
        Assert.Equal(frame, change.Encode(4));
    }

    [Fact]
    public void WhenEncodingAVersionCommandClassGet_ThenTheRequestedCommandClassFollows()
    {
        // Arrange
        var get = new VersionCommandClassGet { RequestedCommandClass = ZWaveCommandClassId.SwitchBinary };

        // Act
        var bytes = get.Encode(1);

        // Assert
        Assert.Equal(new byte[] { 0x86, 0x13, 0x25 }, bytes);
    }

    [Fact]
    public void WhenDecodingAVersionCommandClassReport_ThenTheCommandClassAndItsVersionAreRead()
    {
        // Arrange
        byte[] frame = [0x86, 0x14, 0x25, 0x02];

        // Act
        var report = Assert.IsType<VersionCommandClassReport>(ZWaveCommandDecoder.Decode(frame));

        // Assert
        Assert.Equal((ZWaveCommandClassId.SwitchBinary, (byte)2), (report.RequestedCommandClass, report.CommandClassVersion));
        Assert.Equal(frame, report.Encode(4));
    }

    [Theory]
    [InlineData(1, new byte[] { 0x30, 0x02 })]
    [InlineData(2, new byte[] { 0x30, 0x02, 0x0C })]
    public void WhenEncodingABinarySensorGet_ThenTheSensorTypeFollowsFromVersion2(byte version, byte[] expected)
    {
        // Arrange
        var get = new SensorBinaryGet { SensorType = 0x0C };

        // Act
        var bytes = get.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void WhenDecodingAVersion2BatteryReport_ThenEveryFlagIsRead()
    {
        // Arrange
        byte[] frame = [0x80, 0x03, 0x64, 0xA5, 0x00];

        // Act
        var report = Assert.IsType<BatteryReport>(ZWaveCommandDecoder.Decode(frame));

        // Assert
        Assert.Equal((byte)100, report.Level);
        Assert.Equal(BatteryChargingStatus.Maintaining, report.ChargingStatus);
        Assert.Equal((true, false, false, true, (byte?)1), (report.Rechargeable, report.BackupBattery, report.Overheating, report.LowFluid, report.ReplaceRecharge));
        Assert.Equal((false, false), (report.Disconnected, report.LowTemperatureStatus));
        Assert.Equal(frame, report.Encode(2));
    }

    [Theory]
    [InlineData(1, new byte[] { 0x80, 0x03, 0x32 })]
    [InlineData(2, new byte[] { 0x80, 0x03, 0x32, 0x40, 0x01 })]
    [InlineData(3, new byte[] { 0x80, 0x03, 0x32, 0x40, 0x03 })]
    public void WhenEncodingABatteryReport_ThenTheLowTemperatureFlagFollowsFromVersion3(byte version, byte[] expected)
    {
        // Arrange
        var report = Assert.IsType<BatteryReport>(ZWaveCommandDecoder.Decode([0x80, 0x03, 0x32, 0x40, 0x03]));

        // Act
        var bytes = report.Encode(version);

        // Assert
        Assert.Equal(BatteryChargingStatus.Charging, report.ChargingStatus);
        Assert.Equal((true, true), (report.Disconnected, report.LowTemperatureStatus));
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void WhenDecodingASensorAlarmReport_ThenTheSourceTypeStateAndDurationAreRead()
    {
        // Arrange
        byte[] frame = [0x9C, 0x02, 0x05, 0x01, 0xFF, 0x00, 0x3C];

        // Act
        var report = Assert.IsType<SensorAlarmReport>(ZWaveCommandDecoder.Decode(frame));

        // Assert
        Assert.Equal(((byte)5, (byte)1, (byte)0xFF, (ushort)60), (report.SourceNodeId, report.SensorType, report.SensorState, report.Seconds));
        Assert.True(report.IsAlarm);
        Assert.Equal(frame, report.Encode(1));
    }
}
