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

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x32 })]
    [InlineData(new byte[] { 0x32, 0x02, 0x21 })]
    public void WhenTheCommandIsMalformed_ThenAMalformedUnknownCommandIsReturned(byte[] frame)
    {
        // Act
        var command = ZWaveCommandDecoder.Decode(frame);

        // Assert
        Assert.Equal(UnknownCommandReason.Malformed, Assert.IsType<UnknownCommand>(command).Reason);
    }

    [Fact]
    public void WhenDecodingAnOpaqueCommand_ThenThePayloadIsKept()
    {
        // Act
        var command = ZWaveCommandDecoder.Decode([0x5B, 0x02, 0x03, 0x00]);

        // Assert
        Assert.Equal(new byte[] { 0x03, 0x00 }, Assert.IsType<CentralSceneSupportedReport>(command).Payload.ToArray());
    }
}
