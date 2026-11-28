using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class ZWaveEncapsulationTests
{
    [Fact]
    public void WhenAPlainCommandIsReceived_ThenItIsReturnedForTheRootEndpoint()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x25, 0x03, 0xFF]).Single();

        // Assert
        Assert.IsType<SwitchBinaryReport>(received.Command);
        Assert.Equal(0, received.Endpoint);
        Assert.Equal(ZWaveEncapsulationLayers.None, received.Encapsulation);
        Assert.Null(received.SupervisionSessionId);
    }

    [Fact]
    public void WhenAMultiChannelCommandIsReceived_ThenTheSourceEndpointIsSet()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x60, 0x0D, 0x02, 0x00, 0x25, 0x03, 0xFF]).Single();

        // Assert
        Assert.Equal(true, Assert.IsType<SwitchBinaryReport>(received.Command).IsOn);
        Assert.Equal(2, received.Endpoint);
        Assert.Equal(ZWaveEncapsulationLayers.MultiChannel, received.Encapsulation);
    }

    [Fact]
    public void WhenAMultiCommandIsReceived_ThenEveryInnerCommandIsReturnedInOrder()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x8F, 0x01, 0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0x80, 0x03, 0x64]);

        // Assert
        Assert.Collection(received,
            first => Assert.IsType<SwitchBinaryReport>(first.Command),
            second => Assert.Equal((byte)100, Assert.IsType<BatteryReport>(second.Command).Level));
        Assert.All(received, command => Assert.Equal(ZWaveEncapsulationLayers.MultiCommand, command.Encapsulation));
    }

    [Fact]
    public void WhenASupervisedCommandIsReceived_ThenTheSessionIsKeptAndTheReportSaysSuccess()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x85, 0x03, 0x25, 0x01, 0xFF]).Single();
        var report = ZWaveEncapsulation.CreateSupervisionReport(received);

        // Assert
        Assert.IsType<SwitchBinarySet>(received.Command);
        Assert.Equal((byte)5, received.SupervisionSessionId);
        Assert.Equal(new byte[] { 0x6C, 0x02, 0x05, 0xFF, 0x00 }, report.Encode(1));
    }

    [Fact]
    public void WhenASupervisedCommandIsUnknown_ThenTheReportSaysNoSupport()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x05, 0x02, 0xEE, 0x01]).Single();

        // Assert
        Assert.Equal(SupervisionStatus.NoSupport, ZWaveEncapsulation.CreateSupervisionReport(received).Status);
    }

    [Fact]
    public void WhenTheCrc16ChecksumMatches_ThenTheInnerCommandIsReturned()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x56, 0x01, 0x20, 0x03, 0xFF, 0x92, 0xA8]).Single();

        // Assert
        Assert.IsType<BasicReport>(received.Command);
        Assert.Equal(ZWaveEncapsulationLayers.Crc16, received.Encapsulation);
    }

    [Theory]
    [InlineData(new byte[] { 0x56, 0x01, 0x20, 0x03, 0xFF, 0x92, 0xA9 })]
    [InlineData(new byte[] { 0x60, 0x0D, 0x01, 0x00, 0x60, 0x0D, 0x02, 0x00, 0x25, 0x03, 0xFF })]
    [InlineData(new byte[] { 0x8F, 0x01, 0x01, 0x05, 0x25, 0x03 })]
    public void WhenAnEncapsulationIsInvalid_ThenOneMalformedCommandIsReturned(byte[] frame)
    {
        // Act
        var received = ZWaveEncapsulation.Decode(frame).Single();

        // Assert
        Assert.Equal(UnknownCommandReason.Malformed, Assert.IsType<UnknownCommand>(received.Command).Reason);
    }

    [Theory]
    [InlineData(new byte[] { 0x98, 0x81, 0x01 })]
    [InlineData(new byte[] { 0x9F, 0x03, 0x01 })]
    [InlineData(new byte[] { 0x55, 0xC0, 0x01 })]
    public void WhenAFrameNeedsSecurityOrSegmentation_ThenItIsUnsupported(byte[] frame)
    {
        // Act
        var received = ZWaveEncapsulation.Decode(frame).Single();

        // Assert
        Assert.Equal(UnknownCommandReason.Unsupported, Assert.IsType<UnknownCommand>(received.Command).Reason);
    }

    [Fact]
    public void WhenEncodingForAnEndpoint_ThenTheCommandIsWrappedInMultiChannel()
    {
        // Arrange
        var set = new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On };

        // Act
        var root = ZWaveEncapsulation.Encode(set, version: 1, endpoint: 0);
        var endpoint = ZWaveEncapsulation.Encode(set, version: 1, endpoint: 2);

        // Assert
        Assert.Equal(new byte[] { 0x25, 0x01, 0xFF }, root);
        Assert.Equal(new byte[] { 0x60, 0x0D, 0x00, 0x02, 0x25, 0x01, 0xFF }, endpoint);
        Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveEncapsulation.Encode(set, version: 1, endpoint: 128));
    }
}
