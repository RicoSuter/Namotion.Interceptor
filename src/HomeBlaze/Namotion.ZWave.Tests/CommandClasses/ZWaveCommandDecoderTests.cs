using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ZWaveCommandDecoderTests
{
    [Fact]
    public void WhenDecodingAKnownCommand_ThenItsRecordIsReturned()
    {
        // Act
        var command = ZWaveCommandDecoder.Decode([0x25, 0x03, 0xFF]);

        // Assert
        var report = Assert.IsType<SwitchBinaryReport>(command);
        Assert.Equal(SwitchBinaryCurrentValue.On, report.CurrentValue);
        Assert.Equal(ZWaveCommandClassId.SwitchBinary, command.CommandClass);
        Assert.Equal(0x03, command.Command);
    }

    [Fact]
    public void WhenTheCommandIsUnknown_ThenAnUnknownCommandWithThePayloadIsReturned()
    {
        // Act
        var command = ZWaveCommandDecoder.Decode([0xEE, 0x01, 0x02]);

        // Assert
        var unknown = Assert.IsType<UnknownCommand>(command);
        Assert.Equal(UnknownCommandReason.Unknown, unknown.Reason);
        Assert.Equal(new byte[] { 0x02 }, unknown.Payload.ToArray());
    }

    [Fact]
    public void WhenTheDefinitionRejectsThePayload_ThenAMalformedUnknownCommandIsReturned()
    {
        // Act
        var command = ZWaveCommandDecoder.Decode([0x32, 0x02, 0x21]);

        // Assert
        Assert.Equal(UnknownCommandReason.Malformed, Assert.IsType<UnknownCommand>(command).Reason);
    }

    [Theory]
    [InlineData(new byte[] { 0x25, 0x03, 0xFF })]
    [InlineData(new byte[] { 0xEE, 0x01, 0x02 })]
    [InlineData(new byte[] { 0x32, 0x02, 0x21 })]
    [InlineData(new byte[] { 0x55, 0xC2, 0x01, 0x02 })]
    public void WhenDecodingTheCommandClassCommandAndPayloadSeparately_ThenTheResultEqualsTheDecodedFrame(byte[] frame)
    {
        // Act
        var command = ZWaveCommandDecoder.Decode(frame[0], frame[1], frame.AsSpan(2));

        // Assert
        Assert.Equal(ZWaveCommandDecoder.Decode(frame), command);
    }

    [Theory]
    [InlineData(new byte[] { 0x55, 0xC0, 0x01, 0x02 }, 0x00)]
    [InlineData(new byte[] { 0x55, 0xC2, 0x01, 0x02 }, 0x02)]
    [InlineData(new byte[] { 0x55, 0xC7, 0x01, 0x02 }, 0x07)]
    public void WhenTheCommandByteCarriesData_ThenTheCommandIsDecodedAndEncodesBackToTheFrame(byte[] frame, byte commandData)
    {
        // Act
        var command = ZWaveCommandDecoder.Decode(frame);
        var encoded = command.Encode(2);

        // Assert
        var segment = Assert.IsType<TransportServiceCommandFirstSegment>(command);
        Assert.Equal(commandData, segment.CommandData);
        Assert.Equal(new byte[] { 0x01, 0x02 }, segment.Payload.ToArray());
        Assert.Equal(frame[1], command.Command);
        Assert.Equal(frame, encoded);
    }

    [Fact]
    public void WhenTheDataOfTheCommandByteOverlapsTheCommandId_ThenEncodingFails()
    {
        // Arrange
        var segment = new TransportServiceCommandFirstSegment { CommandData = 0x08, Payload = new byte[] { 0x01 } };

        // Act & Assert
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => segment.Encode(2));
        Assert.Equal("CommandData", exception.ParamName);
    }
}
