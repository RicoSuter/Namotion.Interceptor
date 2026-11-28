using System.Buffers;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ZWaveEncodingTests
{
    [Fact]
    public void WhenAFieldValueFitsItsMask_ThenItIsShiftedIntoPlace()
    {
        // Act
        var value = ZWaveEncoding.Field(5, 0x38, 3, "Scale");

        // Assert
        Assert.Equal(0x28, value);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(-1)]
    public void WhenAFieldValueDoesNotFitItsMask_ThenEncodingFails(int value)
    {
        // Act & Assert
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveEncoding.Field(value, 0x38, 3, "Scale"));
        Assert.Equal("Scale", exception.ParamName);
    }

    [Fact]
    public void WhenWritingIntegers_ThenTheyAreBigEndian()
    {
        // Arrange
        var buffer = new ArrayBufferWriter<byte>();

        // Act
        ZWaveEncoding.WriteByte(buffer, 0x12);
        ZWaveEncoding.WriteUInt16(buffer, 0x3456);
        ZWaveEncoding.WriteUInt24(buffer, 0x789A01);
        ZWaveEncoding.WriteUInt32(buffer, 0x02030405);

        // Assert
        Assert.Equal(new byte[] { 0x12, 0x34, 0x56, 0x78, 0x9A, 0x01, 0x02, 0x03, 0x04, 0x05 }, buffer.WrittenSpan.ToArray());
    }

    [Fact]
    public void WhenAThreeByteIntegerIsTooLarge_ThenWritingFails()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveEncoding.WriteUInt24(new ArrayBufferWriter<byte>(), 0x1000000));
    }

    [Fact]
    public void WhenFixedBytesHaveAnotherLength_ThenWritingFails()
    {
        // Act & Assert
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveEncoding.WriteFixed(new ArrayBufferWriter<byte>(), [0x01], 2, "Code"));
        Assert.Equal("Code", exception.ParamName);
    }

    [Theory]
    [InlineData(new[] { 3, -1, 3 }, 3)]
    [InlineData(new[] { -1, -1 }, 0)]
    public void WhenParametersShareASizeField_ThenTheCommonLengthIsUsed(int[] lengths, int expected)
    {
        // Act
        var length = ZWaveEncoding.SharedLength("MeterReport", "Size", lengths);

        // Assert
        Assert.Equal(expected, length);
    }

    [Fact]
    public void WhenParametersSharingASizeFieldDiffer_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => ZWaveEncoding.SharedLength("MeterReport", "Size", 2, 4));
    }

    [Fact]
    public void WhenTheVersionIsBelowTheCommand_ThenEncodingFails()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveEncoding.ThrowIfVersionUnsupported(1, 2, "MeterSupportedGet"));
    }

    [Fact]
    public void WhenAFrameIsShorterThanTwoBytes_ThenTheUnknownCommandIsMalformed()
    {
        // Act
        var command = UnknownCommand.Create([0x20], UnknownCommandReason.Unknown);

        // Assert
        Assert.Equal((ZWaveCommandClassId)0x20, command.CommandClass);
        Assert.Equal(UnknownCommandReason.Malformed, command.Reason);
        Assert.True(command.Payload.IsEmpty);
    }

    [Fact]
    public void WhenEncodingAnUnknownCommand_ThenItsBytesAreWrittenUnchanged()
    {
        // Arrange
        var command = UnknownCommand.Create([0xEE, 0x01, 0x02, 0x03], UnknownCommandReason.Unknown);

        // Act
        var bytes = command.Encode(1);

        // Assert
        Assert.Equal(new byte[] { 0xEE, 0x01, 0x02, 0x03 }, bytes);
    }
}
