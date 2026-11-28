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
    public void WhenAMultiInstanceCommandIsReceived_ThenTheInstanceIsTheEndpoint()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x60, 0x06, 0x03, 0x25, 0x03, 0xFF]).Single();

        // Assert
        Assert.Equal(true, Assert.IsType<SwitchBinaryReport>(received.Command).IsOn);
        Assert.Equal(3, received.Endpoint);
        Assert.Equal(ZWaveEncapsulationLayers.MultiChannel, received.Encapsulation);
    }

    [Fact]
    public void WhenAMultiInstanceInstanceIsAbove127_ThenTheEncapsulationIsMalformed()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x60, 0x06, 0xC8, 0x6C, 0x01, 0x05, 0x03, 0x25, 0x01, 0xFF]).Single();

        // Assert
        Assert.Equal(UnknownCommandReason.Malformed, Assert.IsType<UnknownCommand>(received.Command).Reason);
        Assert.Equal(0, received.Endpoint);
        Assert.Equal(ZWaveEncapsulationLayers.None, received.Encapsulation);
        Assert.Null(received.SupervisionSessionId);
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
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x85, 0x03, 0x25, 0x01, 0xFF]);
        var answer = ZWaveEncapsulation.CreateSupervisionReports(received).Single();

        // Assert
        Assert.IsType<SwitchBinarySet>(received.Single().Command);
        Assert.Equal((byte)5, received.Single().SupervisionSessionId);
        Assert.Equal(0, answer.Endpoint);
        Assert.Equal(new byte[] { 0x6C, 0x02, 0x05, 0xFF, 0x00 }, answer.Report.Encode(1));
    }

    [Fact]
    public void WhenASupervisedCommandIsUnknown_ThenTheReportSaysNoSupport()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x05, 0x02, 0xEE, 0x01]);

        // Assert
        Assert.Equal(SupervisionStatus.NoSupport, ZWaveEncapsulation.CreateSupervisionReports(received).Single().Report.Status);
    }

    [Fact]
    public void WhenASupervisedMultiCommandIsReceived_ThenItsSessionGetsOneAnswer()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x05, 0x0B, 0x8F, 0x01, 0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0x80, 0x03, 0x64]);
        var answers = ZWaveEncapsulation.CreateSupervisionReports(received);

        // Assert
        Assert.Equal(2, received.Length);
        Assert.All(received, command => Assert.Equal((byte)5, command.SupervisionSessionId));
        var answer = Assert.Single(answers);
        Assert.Equal((byte)5, answer.Report.SessionId);
        Assert.Equal(SupervisionStatus.Success, answer.Report.Status);
    }

    [Fact]
    public void WhenASupervisedMultiCommandHasAnUnknownCommand_ThenItsAnswerSaysNoSupport()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x05, 0x0B, 0x8F, 0x01, 0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0xEE, 0x01, 0x00]);
        var answers = ZWaveEncapsulation.CreateSupervisionReports(received);

        // Assert
        Assert.Equal(SupervisionStatus.NoSupport, Assert.Single(answers).Report.Status);
    }

    [Fact]
    public void WhenSupervisedCommandsComeFromTwoEndpoints_ThenEachSessionIsAnsweredToItsEndpoint()
    {
        // Arrange
        byte[] first = [0x60, 0x0D, 0x01, 0x00, 0x6C, 0x01, 0x05, 0x03, 0x25, 0x01, 0xFF];
        byte[] second = [0x60, 0x0D, 0x02, 0x00, 0x6C, 0x01, 0x06, 0x02, 0xEE, 0x01];

        // Act
        var answers = ZWaveEncapsulation.CreateSupervisionReports(ZWaveEncapsulation.Decode([0x8F, 0x01, 0x02, (byte)first.Length, .. first, (byte)second.Length, .. second]));

        // Assert
        Assert.Collection(answers,
            answer => Assert.Equal((1, (byte)5, SupervisionStatus.Success), (answer.Endpoint, answer.Report.SessionId, answer.Report.Status)),
            answer => Assert.Equal((2, (byte)6, SupervisionStatus.NoSupport), (answer.Endpoint, answer.Report.SessionId, answer.Report.Status)));
    }

    [Fact]
    public void WhenNoCommandIsSupervised_ThenThereIsNoAnswer()
    {
        // Act
        var answers = ZWaveEncapsulation.CreateSupervisionReports(ZWaveEncapsulation.Decode([0x25, 0x03, 0xFF]));

        // Assert
        Assert.Empty(answers);
    }

    [Theory]
    [InlineData(new byte[] { 0x8F, 0x01, 0x00 }, ZWaveEncapsulationLayers.None, null)]
    [InlineData(new byte[] { 0x6C, 0x01, 0x05, 0x03, 0x8F, 0x01, 0x00 }, ZWaveEncapsulationLayers.Supervision, (byte)5)]
    [InlineData(new byte[] { 0x56, 0x01, 0x8F, 0x01, 0x00, 0x7B, 0x97 }, ZWaveEncapsulationLayers.Crc16, null)]
    public void WhenAMultiCommandIsEmpty_ThenOneMalformedCommandKeepsTheContext(byte[] frame, ZWaveEncapsulationLayers layers, byte? sessionId)
    {
        // Act
        var received = ZWaveEncapsulation.Decode(frame).Single();

        // Assert
        Assert.Equal(UnknownCommandReason.Malformed, Assert.IsType<UnknownCommand>(received.Command).Reason);
        Assert.Equal(layers, received.Encapsulation);
        Assert.Equal(sessionId, received.SupervisionSessionId);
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
    [InlineData(new byte[] { 0x60, 0x06, 0x01, 0x60, 0x0D, 0x02, 0x00, 0x25, 0x03, 0xFF })]
    [InlineData(new byte[] { 0x60, 0x0D, 0x01, 0x00, 0x60, 0x06, 0x02, 0x25, 0x03, 0xFF })]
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
