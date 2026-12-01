using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ZWaveReaderTests
{
    [Fact]
    public void WhenReadingIntegers_ThenTheyAreBigEndian()
    {
        // Arrange
        var reader = new ZWaveReader([0x12, 0x34, 0x56, 0x78, 0x9A, 0x01, 0x02, 0x03, 0x04, 0x05]);

        // Act
        var hasByte = reader.TryReadByte(out var value8);
        var hasWord = reader.TryReadUInt16(out var value16);
        var hasUInt24 = reader.TryReadUInt24(out var value24);
        var hasUInt32 = reader.TryReadUInt32(out var value32);

        // Assert
        Assert.True(hasByte && hasWord && hasUInt24 && hasUInt32);
        Assert.Equal(0x12, value8);
        Assert.Equal(0x3456, value16);
        Assert.Equal(0x789A01u, value24);
        Assert.Equal(0x02030405u, value32);
        Assert.True(reader.IsEnd);
    }

    [Fact]
    public void WhenTooFewBytesRemain_ThenAReadFailsAndConsumesNothing()
    {
        // Arrange
        var reader = new ZWaveReader([0x01]);

        // Act
        var hasWord = reader.TryReadUInt16(out _);

        // Assert
        Assert.False(hasWord);
        Assert.Equal(1, reader.Remaining);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void WhenReadingBytesOfAnInvalidLength_ThenTheReadFails(int length)
    {
        // Arrange
        var reader = new ZWaveReader([0x01, 0x02]);

        // Act
        var hasBytes = reader.TryReadBytes(length, out _);

        // Assert
        Assert.False(hasBytes);
        Assert.Equal(2, reader.Remaining);
    }
}
