using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ValueEqualityTests
{
    [Fact]
    public void WhenTheSameReportIsDecodedTwice_ThenTheRecordsAreEqualWithEqualHashes()
    {
        // Act
        var first = ZWaveCommandDecoder.Decode([0x31, 0x05, 0x01, 0x22, 0x00, 0xE6]);
        var second = ZWaveCommandDecoder.Decode([0x31, 0x05, 0x01, 0x22, 0x00, 0xE6]);

        // Assert
        Assert.IsType<SensorMultilevelReport>(first);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void WhenAByteOfTheValueDiffers_ThenTheRecordsAreNotEqual()
    {
        // Act
        var first = ZWaveCommandDecoder.Decode([0x31, 0x05, 0x01, 0x22, 0x00, 0xE6]);
        var second = ZWaveCommandDecoder.Decode([0x31, 0x05, 0x01, 0x22, 0x00, 0xE7]);

        // Assert
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void WhenGroupEntriesAreDecodedTwice_ThenTheRecordsAreEqualWithEqualHashes()
    {
        // Arrange
        byte[] frame = [0x8F, 0x01, 0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0x80, 0x03, 0x64];

        // Act
        var first = ZWaveCommandDecoder.Decode(frame);
        var second = ZWaveCommandDecoder.Decode(frame);
        var other = ZWaveCommandDecoder.Decode([0x8F, 0x01, 0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0x80, 0x03, 0x63]);

        // Assert
        Assert.IsType<MultiCmdEncap>(first);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void WhenAnOptionalBytesParameterIsAbsentInOneRecord_ThenTheRecordsAreNotEqual()
    {
        // Arrange
        var empty = new ThermostatModeSet { Mode = ThermostatModeMode.Heat, ManufacturerData = ReadOnlyMemory<byte>.Empty };

        // Act
        var absent = empty with { ManufacturerData = null };

        // Assert
        Assert.NotEqual(empty, absent);
        Assert.Equal(empty, empty with { ManufacturerData = Array.Empty<byte>() });
    }

    [Fact]
    public void WhenAGroupIsDefaultOrEmpty_ThenTheRecordsAreEqual()
    {
        // Arrange
        var empty = new MultiCmdEncap { EncapsulatedCommands = [] };

        // Act
        var defaulted = empty with { EncapsulatedCommands = default };

        // Assert
        Assert.Equal(empty, defaulted);
        Assert.Equal(empty.GetHashCode(), defaulted.GetHashCode());
    }

    [Fact]
    public void WhenAnOpaqueCommandIsDecodedTwice_ThenTheRecordsAreEqual()
    {
        // Act
        var first = ZWaveCommandDecoder.Decode([0x5B, 0x02, 0x03, 0x01, 0x80, 0x01]);
        var second = ZWaveCommandDecoder.Decode([0x5B, 0x02, 0x03, 0x01, 0x80, 0x01]);

        // Assert
        Assert.IsType<CentralSceneSupportedReport>(first);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void WhenAnUnknownCommandIsDecodedTwice_ThenTheRecordsAreEqual()
    {
        // Act
        var first = ZWaveCommandDecoder.Decode([0xEE, 0x01, 0x02, 0x03]);
        var second = ZWaveCommandDecoder.Decode([0xEE, 0x01, 0x02, 0x03]);
        var other = ZWaveCommandDecoder.Decode([0xEE, 0x01, 0x02, 0x04]);

        // Assert
        Assert.IsType<UnknownCommand>(first);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void WhenTheSameCommandClassListIsParsedTwice_ThenTheListsAreEqual()
    {
        // Arrange
        byte[] list = [0x25, 0x26, 0xEF, 0x20];

        // Act
        var first = ZWaveCommandClassList.Parse(list);
        var second = ZWaveCommandClassList.Parse(list);

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, ZWaveCommandClassList.Parse([0x25, 0xEF, 0x20]));
    }
}
