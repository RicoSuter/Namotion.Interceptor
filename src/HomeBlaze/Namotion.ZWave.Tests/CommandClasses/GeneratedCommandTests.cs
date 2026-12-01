using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class GeneratedCommandTests
{
    [Fact]
    public void WhenDecodingAVersion6MeterReport_ThenEveryParameterIsRead()
    {
        // Arrange
        byte[] payload = [0x21, 0x34, 0x00, 0x00, 0x03, 0xE8, 0x00, 0x3C, 0x00, 0x00, 0x03, 0x84, 0x00];

        // Act
        var decoded = MeterReport.TryDecode(payload, out var report);

        // Assert
        Assert.True(decoded);
        Assert.Equal(MeterType.ElectricMeter, report!.MeterType);
        Assert.Equal(MeterReportRateType.Import, report.RateType);
        Assert.False(report.ScaleBit2);
        Assert.Equal(2, report.ScaleBits10);
        Assert.Equal(1, report.Precision);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x03, 0xE8 }, report.MeterValue.ToArray());
        Assert.Equal((ushort)60, report.DeltaTime);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x03, 0x84 }, report.PreviousMeterValue!.Value.ToArray());
        Assert.Equal((byte)0, report.Scale2);
    }

    [Fact]
    public void WhenDecodingAVersion1MeterReport_ThenTheLaterParametersAreNull()
    {
        // Act
        var decoded = MeterReport.TryDecode([0x01, 0x09, 0x05], out var report);

        // Assert
        Assert.True(decoded);
        Assert.Equal(new byte[] { 0x05 }, report!.MeterValue.ToArray());
        Assert.Null(report.DeltaTime);
        Assert.Null(report.PreviousMeterValue);
        Assert.Null(report.Scale2);
    }

    [Fact]
    public void WhenDeltaTimeIsZero_ThenThePreviousValueIsAbsent()
    {
        // Act
        var decoded = MeterReport.TryDecode([0x21, 0x31, 0x64, 0x00, 0x00, 0x00], out var report);

        // Assert
        Assert.True(decoded);
        Assert.Equal((ushort)0, report!.DeltaTime);
        Assert.Null(report.PreviousMeterValue);
        Assert.Equal((byte)0, report.Scale2);
    }

    [Fact]
    public void WhenARequiredParameterIsMissing_ThenDecodingFails()
    {
        // Act
        var withoutProperties = MeterReport.TryDecode([0x21], out _);
        var withoutValue = MeterReport.TryDecode([0x21, 0x34, 0x00], out _);

        // Assert
        Assert.False(withoutProperties);
        Assert.False(withoutValue);
    }

    [Fact]
    public void WhenEncodingAMeterReport_ThenTheLayoutFollowsTheVersion()
    {
        // Arrange
        var report = CreateMeterReport() with { DeltaTime = 0, Scale2 = 0 };

        // Act
        var version1 = report.Encode(1);
        var version6 = report.Encode(6);

        // Assert
        Assert.Equal(new byte[] { 0x32, 0x02, 0x01, 0x31, 0x64 }, version1);
        Assert.Equal(new byte[] { 0x32, 0x02, 0x21, 0x31, 0x64, 0x00, 0x00, 0x00 }, version6);
    }

    [Fact]
    public void WhenAnOptionalParameterIsMissing_ThenEncodingStopsBeforeIt()
    {
        // Act
        var bytes = CreateMeterReport().Encode(6);

        // Assert
        Assert.Equal(new byte[] { 0x32, 0x02, 0x21, 0x31, 0x64 }, bytes);
    }

    [Fact]
    public void WhenALaterParameterIsSetWithoutAnEarlierOne_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => (CreateMeterReport() with { Scale2 = 1 }).Encode(6));
    }

    [Fact]
    public void WhenAConditionalParameterIsSetAlthoughItsConditionIsFalse_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => (CreateMeterReport() with { DeltaTime = 0, PreviousMeterValue = new byte[] { 0x01 } }).Encode(6));
    }

    [Fact]
    public void WhenAConditionalParameterIsMissingAlthoughItsConditionHolds_ThenEncodingStopsBeforeIt()
    {
        // Act
        var bytes = (CreateMeterReport() with { DeltaTime = 5 }).Encode(6);

        // Assert
        Assert.Equal(new byte[] { 0x32, 0x02, 0x21, 0x31, 0x64, 0x00, 0x05 }, bytes);
    }

    [Fact]
    public void WhenAConditionalParameterIsMissingButALaterOneIsSet_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => (CreateMeterReport() with { DeltaTime = 5, Scale2 = 0 }).Encode(6));
    }

    [Fact]
    public void WhenTheSequenceNumberOfATruncatedNotificationReportIsMissing_ThenItEncodesBackToTheSameBytes()
    {
        // Arrange
        byte[] payload = [0x00, 0x00, 0x00, 0xFF, 0x06, 0x16, 0x80];

        // Act
        var decoded = NotificationReport.TryDecode(payload, out var report);
        var encoded = report!.Encode(ZWaveCommandClasses.GetLatestVersion(ZWaveCommandClassId.Notification));

        // Assert
        Assert.True(decoded);
        Assert.True(report!.Sequence);
        Assert.Null(report.SequenceNumber);
        Assert.Equal([0x71, 0x05, .. payload], encoded);
    }

    [Fact]
    public void WhenAVersion2NotificationReportHasEventParametersWithoutSequence_ThenItsLengthIsWrittenWithoutTheSequenceBit()
    {
        // Act
        var bytes = CreateNotificationReport().Encode(2);

        // Assert
        Assert.Equal(new byte[] { 0x71, 0x05, 0x00, 0x00, 0x00, 0xFF, 0x06, 0x16, 0x01, 0x42 }, bytes);
    }

    [Fact]
    public void WhenAVersion3NotificationReportHasEventParametersWithoutSequence_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => CreateNotificationReport().Encode(3));
    }

    [Fact]
    public void WhenParametersSharingASizeFieldDifferInLength_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => (CreateMeterReport() with { DeltaTime = 5, PreviousMeterValue = new byte[] { 0x01, 0x02 } }).Encode(6));
    }

    [Fact]
    public void WhenAFieldValueDoesNotFit_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => (CreateMeterReport() with { ScaleBits10 = 4 }).Encode(6));
    }

    [Fact]
    public void WhenTheVersionIsBelowTheCommand_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeterSupportedGet().Encode(1));
    }

    [Fact]
    public void WhenAVersion1NodeGetsANewerParameter_ThenItIsNotSent()
    {
        // Arrange
        var set = new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On, Duration = SwitchBinarySetDuration.Default };

        // Act
        var version1 = set.Encode(1);
        var version2 = set.Encode(2);

        // Assert
        Assert.Equal(new byte[] { 0x25, 0x01, 0xFF }, version1);
        Assert.Equal(new byte[] { 0x25, 0x01, 0xFF, 0xFF }, version2);
    }

    [Fact]
    public void WhenAVersionLacksTheSizedParameter_ThenItsSizeFieldIsZero()
    {
        // Arrange
        var set = new ThermostatModeSet { Mode = ThermostatModeMode.Heat, ManufacturerData = new byte[] { 0xA0, 0xA1 } };

        // Act
        var version2 = set.Encode(2);
        var version3 = set.Encode(3);

        // Assert
        Assert.Equal(new byte[] { 0x40, 0x01, 0x01 }, version2);
        Assert.Equal(new byte[] { 0x40, 0x01, 0x41, 0xA0, 0xA1 }, version3);
    }

    [Fact]
    public void WhenASizedParameterIsTruncated_ThenItIsNullAndEncodesWithSizeZero()
    {
        // Arrange
        byte[] frame = [0x40, 0x01, 0x41];

        // Act
        var decoded = Assert.IsType<ThermostatModeSet>(ZWaveCommandDecoder.Decode(frame));
        var encoded = decoded.Encode(3);
        var decodedAgain = Assert.IsType<ThermostatModeSet>(ZWaveCommandDecoder.Decode(encoded));

        // Assert
        Assert.Null(decoded.ManufacturerData);
        Assert.Equal(new byte[] { 0x40, 0x01, 0x01 }, encoded);
        Assert.True(decodedAgain.ManufacturerData!.Value.IsEmpty);
        Assert.Equal(encoded, decodedAgain.Encode(3));
    }

    [Fact]
    public void WhenTheSequenceFlagIsSet_ThenTheSequenceNumberIsRead()
    {
        // Act
        var withSequence = NotificationReport.TryDecode([0x00, 0x00, 0x00, 0xFF, 0x06, 0x16, 0x80, 0x07], out var sequenced);
        var withoutSequence = NotificationReport.TryDecode([0x00, 0x00, 0x00, 0xFF, 0x06, 0x16, 0x00], out var plain);

        // Assert
        Assert.True(withSequence && withoutSequence);
        Assert.Equal((byte)7, sequenced!.SequenceNumber);
        Assert.Equal(NotificationType.AccessControl, sequenced.NotificationType);
        Assert.Equal((byte)0x16, sequenced.Event);
        Assert.Null(plain!.SequenceNumber);
        Assert.True(plain.EventParameter!.Value.IsEmpty);
    }

    [Fact]
    public void WhenTheGroupAfterASizeFieldIsTruncated_ThenTheDecodedCommandEncodesWithAnEmptyGroup()
    {
        // Arrange
        byte[] payload = [0x00, 0x86, 0x00, 0x01, 0x12, 0x34, 0xFF, 0x01, 0x00, 0x28, 0x00];
        var latestVersion = ZWaveCommandClasses.GetLatestVersion(ZWaveCommandClassId.FirmwareUpdateMd);

        // Act
        var decoded = FirmwareUpdateMdFirmwareMdReport.TryDecode(payload, out var report);
        var encoded = report!.Encode(latestVersion);
        var decodedAgain = FirmwareUpdateMdFirmwareMdReport.TryDecode(encoded.AsSpan(2), out var reportAgain);

        // Assert
        Assert.True(decoded && decodedAgain);
        Assert.Null(report!.Entries);
        Assert.Equal((ushort)0x28, report.MaxFragmentSize);
        Assert.Equal(new byte[] { 0x7A, 0x02, 0x00, 0x86, 0x00, 0x01, 0x12, 0x34, 0xFF, 0x00, 0x00, 0x28 }, encoded);
        Assert.Empty(reportAgain!.Entries!.Value);
        Assert.Equal(encoded, reportAgain.Encode(latestVersion));
    }

    [Fact]
    public void WhenDecodingAVersionReportWithFirmwareTargets_ThenTheEntriesAreReadAndEncodedBack()
    {
        // Arrange
        byte[] payload = [0x03, 0x04, 0x36, 0x01, 0x02, 0x00, 0x02, 0x05, 0x06, 0x07, 0x08];

        // Act
        var decoded = VersionReport.TryDecode(payload, out var report);
        var encoded = report!.Encode(ZWaveCommandClasses.GetLatestVersion(ZWaveCommandClassId.Version));

        // Assert
        Assert.True(decoded);
        Assert.Equal((byte)0x36, report!.ZWaveProtocolSubVersion);
        Assert.Equal([(5, 6), (7, 8)], report.Entries!.Value.Select(entry => ((int)entry.FirmwareVersion, (int)entry.FirmwareSubVersion)));
        Assert.Equal([0x86, 0x12, .. payload], encoded);
    }

    [Fact]
    public void WhenDecodingAMultiCommandEncapsulation_ThenEveryInnerCommandIsAnEntry()
    {
        // Arrange
        byte[] payload = [0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0x80, 0x03, 0x64];

        // Act
        var decoded = MultiCmdEncap.TryDecode(payload, out var encapsulation);
        var encoded = encapsulation!.Encode(1);

        // Assert
        Assert.True(decoded);
        Assert.Collection(encapsulation!.EncapsulatedCommands,
            entry => Assert.Equal((ZWaveCommandClassId.SwitchBinary, (byte)0x03, "FF"), (entry.EncapsulatedCommandClass, entry.EncapsulatedCommand, Convert.ToHexString(entry.Data.Span))),
            entry => Assert.Equal((ZWaveCommandClassId.Battery, (byte)0x03, "64"), (entry.EncapsulatedCommandClass, entry.EncapsulatedCommand, Convert.ToHexString(entry.Data.Span))));
        Assert.Equal([0x8F, 0x01, .. payload], encoded);
    }

    [Fact]
    public void WhenEncodingAConfigurationSet_ThenTheSizeFieldIsComputed()
    {
        // Arrange
        var set = new ConfigurationSet { ParameterNumber = 3, Default = false, ConfigurationValue = new byte[] { 0x00, 0x10 } };

        // Act
        var bytes = set.Encode(1);

        // Assert
        Assert.Equal(new byte[] { 0x70, 0x04, 0x03, 0x02, 0x00, 0x10 }, bytes);
    }

    [Theory]
    [InlineData(3, new byte[] { 0x32, 0x01, 0x00 })]
    [InlineData(4, new byte[] { 0x32, 0x01, 0x80 })]
    public void WhenAFieldIsNewerThanTheVersion_ThenItsBitsStayZero(byte version, byte[] expected)
    {
        // Arrange
        var get = new MeterGet { Scale = 0, RateType = MeterGetRateType.Export };

        // Act
        var bytes = get.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void WhenAFieldValueDoesNotFitTheNarrowerMaskOfAnOlderVersion_ThenEncodingFails()
    {
        // Arrange
        var get = new MeterGet { Scale = 5 };

        // Act & Assert
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => get.Encode(2));
        Assert.Equal("Scale", exception.ParamName);
    }

    [Fact]
    public void WhenAFieldValueFitsTheWiderMaskOfItsVersion_ThenItIsWritten()
    {
        // Arrange
        var get = new MeterGet { Scale = 5 };

        // Act
        var bytes = get.Encode(3);

        // Assert
        Assert.Equal(new byte[] { 0x32, 0x01, 0x28 }, bytes);
    }

    [Theory]
    [InlineData(1, new byte[] { 0x26, 0x04, 0x60, 0x32 })]
    [InlineData(2, new byte[] { 0x26, 0x04, 0x60, 0x32 })]
    [InlineData(3, new byte[] { 0x26, 0x04, 0x78, 0x32 })]
    public void WhenEncodingAStartLevelChange_ThenTheFieldsFollowTheVersion(byte version, byte[] expected)
    {
        // Arrange
        var change = new SwitchMultilevelStartLevelChange
        {
            UpDown = SwitchMultilevelUpDown.Down,
            IgnoreStartLevel = true,
            IncDec = SwitchMultilevelIncDec.None,
            StartLevel = 0x32
        };

        // Act
        var bytes = change.Encode(version);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void WhenAStartLevelChangeHasNoDirectionForAnOlderVersion_ThenEncodingFails(byte version)
    {
        // Arrange
        var change = new SwitchMultilevelStartLevelChange
        {
            UpDown = SwitchMultilevelUpDown.None,
            IgnoreStartLevel = true,
            IncDec = SwitchMultilevelIncDec.None,
            StartLevel = 0
        };

        // Act & Assert
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => change.Encode(version));
        Assert.Equal("UpDown", exception.ParamName);
    }

    [Fact]
    public void WhenOnlySomeFieldsOfAnOptionalStructByteAreSet_ThenEncodingFailsNamingTheFirstMissingField()
    {
        // Arrange
        var reset = new MeterReset { MeterType = MeterType.ElectricMeter };

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => reset.Encode(6));
        Assert.Contains("MeterReset.RateType", exception.Message);
    }

    [Fact]
    public void WhenOneFlagOfAnOptionalStructByteIsMissing_ThenEncodingFails()
    {
        // Arrange
        var report = new BatteryReport
        {
            BatteryLevel = 50,
            ReplaceRecharge = 0,
            LowFluid = false,
            Overheating = false,
            BackupBattery = null,
            Rechargeable = true,
            ChargingStatus = BatteryChargingStatus.Charging
        };

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => report.Encode(2));
        Assert.Contains("BatteryReport.BackupBattery", exception.Message);
    }

    [Fact]
    public void WhenTheFieldsOfAnOptionalStructByteAreMissingButItsSizedParameterIsSet_ThenEncodingFails()
    {
        // Arrange
        var reset = new MeterReset { MeterType = MeterType.ElectricMeter, RateType = 1, ScaleBit2 = false, MeterValue = new byte[] { 0x01 } };

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => reset.Encode(6));
        Assert.Contains("MeterReset.ScaleBits10", exception.Message);
    }

    [Fact]
    public void WhenEveryFieldOfAnOptionalStructByteIsSet_ThenItIsWritten()
    {
        // Arrange
        var reset = new MeterReset { MeterType = MeterType.ElectricMeter, RateType = 1, ScaleBit2 = false };

        // Act
        var bytes = reset.Encode(6);

        // Assert
        Assert.Equal(new byte[] { 0x32, 0x05, 0x21 }, bytes);
    }

    private static MeterReport CreateMeterReport() => new()
    {
        MeterType = MeterType.ElectricMeter,
        RateType = MeterReportRateType.Import,
        ScaleBit2 = false,
        ScaleBits10 = 2,
        Precision = 1,
        MeterValue = new byte[] { 0x64 }
    };

    private static NotificationReport CreateNotificationReport() => new()
    {
        V1AlarmType = 0,
        V1AlarmLevel = 0,
        NotificationStatus = NotificationStatus.On,
        NotificationType = NotificationType.AccessControl,
        Event = 0x16,
        EventParameter = new byte[] { 0x42 }
    };
}
