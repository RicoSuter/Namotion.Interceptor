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
        Assert.Null(received.Supervision);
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
        Assert.Equal(ZWaveEncapsulationLayers.MultiChannel | ZWaveEncapsulationLayers.MultiInstance, received.Encapsulation);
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
        Assert.Null(received.Supervision);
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
        var answer = ZWaveEncapsulation.CreateSupervisionAnswers(received).Single();

        // Assert
        Assert.IsType<SwitchBinarySet>(received.Single().Command);
        Assert.Equal((byte)5, received.Single().Supervision?.SessionId);
        Assert.Equal(0, answer.Endpoint);
        Assert.Equal(new byte[] { 0x6C, 0x02, 0x05, 0xFF, 0x00 }, answer.Report.Encode(1));
    }

    [Fact]
    public void WhenASupervisedCommandIsUnknown_ThenTheReportSaysNoSupport()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x05, 0x02, 0xEE, 0x01]);

        // Assert
        Assert.Equal(SupervisionStatus.NoSupport, ZWaveEncapsulation.CreateSupervisionAnswers(received).Single().Report.Status);
    }

    [Fact]
    public void WhenASupervisedMultiCommandIsReceived_ThenItsSessionGetsOneAnswer()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x05, 0x0B, 0x8F, 0x01, 0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0x80, 0x03, 0x64]);
        var answers = ZWaveEncapsulation.CreateSupervisionAnswers(received);

        // Assert
        Assert.Equal(2, received.Length);
        Assert.All(received, command => Assert.Equal((byte)5, command.Supervision?.SessionId));
        var answer = Assert.Single(answers);
        Assert.Equal((byte)5, answer.Report.SessionId);
        Assert.Equal(SupervisionStatus.Success, answer.Report.Status);
    }

    [Fact]
    public void WhenASupervisedMultiCommandHasAnUnknownCommand_ThenItsAnswerSaysNoSupport()
    {
        // Act
        var received = ZWaveEncapsulation.Decode([0x6C, 0x01, 0x05, 0x0B, 0x8F, 0x01, 0x02, 0x03, 0x25, 0x03, 0xFF, 0x03, 0xEE, 0x01, 0x00]);
        var answers = ZWaveEncapsulation.CreateSupervisionAnswers(received);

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
        var answers = ZWaveEncapsulation.CreateSupervisionAnswers(ZWaveEncapsulation.Decode([0x8F, 0x01, 0x02, (byte)first.Length, .. first, (byte)second.Length, .. second]));

        // Assert
        Assert.Collection(answers,
            answer => Assert.Equal((1, (byte)5, SupervisionStatus.Success), (answer.Endpoint, answer.Report.SessionId, answer.Report.Status)),
            answer => Assert.Equal((2, (byte)6, SupervisionStatus.NoSupport), (answer.Endpoint, answer.Report.SessionId, answer.Report.Status)));
    }

    [Fact]
    public void WhenASupervisedMultiCommandCarriesCommandsForTwoEndpoints_ThenTheSessionIsAnsweredOnceToTheEndpointOfTheSupervision()
    {
        // Arrange
        byte[] frame = [0x6C, 0x01, 0x05, 0x13, 0x8F, 0x01, 0x02, 0x07, 0x60, 0x0D, 0x01, 0x00, 0x25, 0x01, 0xFF, 0x07, 0x60, 0x0D, 0x02, 0x00, 0x25, 0x01, 0x00];

        // Act
        var received = ZWaveEncapsulation.Decode(frame);
        var answers = ZWaveEncapsulation.CreateSupervisionAnswers(received);

        // Assert
        Assert.Equal([1, 2], received.Select(command => (int)command.Endpoint));
        var answer = Assert.Single(answers);
        Assert.Equal((0, (byte)5, SupervisionStatus.Success), (answer.Endpoint, answer.Report.SessionId, answer.Report.Status));
        Assert.Equal(ZWaveEncapsulationLayers.None, answer.LayersOutsideSupervision);
    }

    [Theory]
    [InlineData(new byte[] { 0x6C, 0x01, 0x05, 0x03, 0x25, 0x01, 0xFF }, SupervisionStatus.Success)]
    [InlineData(new byte[] { 0x6C, 0x01, 0x05, 0x02, 0xEE, 0x01 }, SupervisionStatus.NoSupport)]
    [InlineData(new byte[] { 0x6C, 0x01, 0x05, 0x03, 0x98, 0x81, 0x01 }, SupervisionStatus.NoSupport)]
    [InlineData(new byte[] { 0x6C, 0x01, 0x05, 0x02, 0x25, 0x01 }, SupervisionStatus.Fail)]
    [InlineData(new byte[] { 0x6C, 0x01, 0x05, 0x03, 0x8F, 0x01, 0x00 }, SupervisionStatus.Fail)]
    [InlineData(new byte[] { 0x6C, 0x01, 0x05, 0x0A, 0x8F, 0x01, 0x02, 0x02, 0x25, 0x01, 0x03, 0xEE, 0x01, 0x00 }, SupervisionStatus.NoSupport)]
    public void WhenASupervisedCommandIsReceived_ThenTheStatusSaysWhetherItWasDecoded(byte[] frame, SupervisionStatus expected)
    {
        // Act
        var answer = ZWaveEncapsulation.CreateSupervisionAnswers(ZWaveEncapsulation.Decode(frame)).Single();

        // Assert
        Assert.Equal(expected, answer.Report.Status);
    }

    [Theory]
    [InlineData(new byte[] { 0x56, 0x01, 0x6C, 0x01, 0x05, 0x03, 0x25, 0x01, 0xFF, 0x99, 0xDE }, 0, ZWaveEncapsulationLayers.Crc16)]
    [InlineData(new byte[] { 0x60, 0x0D, 0x02, 0x00, 0x6C, 0x01, 0x05, 0x03, 0x25, 0x01, 0xFF }, 2, ZWaveEncapsulationLayers.MultiChannel)]
    [InlineData(new byte[] { 0x60, 0x06, 0x02, 0x6C, 0x01, 0x05, 0x03, 0x25, 0x01, 0xFF }, 2, ZWaveEncapsulationLayers.MultiChannel | ZWaveEncapsulationLayers.MultiInstance)]
    public void WhenEncapsulationsAreOutsideTheSupervisionGet_ThenTheAnswerKeepsThem(byte[] frame, byte expectedEndpoint, ZWaveEncapsulationLayers expectedLayers)
    {
        // Act
        var received = ZWaveEncapsulation.Decode(frame).Single();
        var answer = ZWaveEncapsulation.CreateSupervisionAnswers([received]).Single();

        // Assert
        Assert.Equal(new ZWaveSupervisionSession(5, expectedEndpoint, expectedLayers), received.Supervision);
        Assert.Equal(expectedLayers | ZWaveEncapsulationLayers.Supervision, received.Encapsulation);
        Assert.Equal((expectedEndpoint, expectedLayers), (answer.Endpoint, answer.LayersOutsideSupervision));
    }

    [Fact]
    public void WhenNoCommandIsSupervised_ThenThereIsNoAnswer()
    {
        // Act
        var answers = ZWaveEncapsulation.CreateSupervisionAnswers(ZWaveEncapsulation.Decode([0x25, 0x03, 0xFF]));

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
        Assert.Equal(sessionId, received.Supervision?.SessionId);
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

    [Theory]
    [InlineData(0, 2, new byte[] { 0x25, 0x01, 0xFF })]
    [InlineData(0, 0, new byte[] { 0x25, 0x01, 0xFF })]
    [InlineData(2, 2, new byte[] { 0x60, 0x0D, 0x00, 0x02, 0x25, 0x01, 0xFF })]
    [InlineData(2, 4, new byte[] { 0x60, 0x0D, 0x00, 0x02, 0x25, 0x01, 0xFF })]
    [InlineData(2, 1, new byte[] { 0x60, 0x06, 0x02, 0x25, 0x01, 0xFF })]
    public void WhenEncodingForAnEndpoint_ThenTheEncapsulationFollowsTheMultiChannelVersion(byte endpoint, byte multiChannelVersion, byte[] expected)
    {
        // Arrange
        var set = new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On };

        // Act
        var bytes = ZWaveEncapsulation.Encode(set, version: 1, endpoint, multiChannelVersion);

        // Assert
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData(128, 2)]
    [InlineData(2, 0)]
    public void WhenTheEndpointCannotBeAddressed_ThenEncodingFails(byte endpoint, byte multiChannelVersion)
    {
        // Arrange
        var set = new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On };

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveEncapsulation.Encode(set, version: 1, endpoint, multiChannelVersion));
    }
}
