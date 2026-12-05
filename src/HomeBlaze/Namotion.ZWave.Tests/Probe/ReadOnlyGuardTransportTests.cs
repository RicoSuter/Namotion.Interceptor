extern alias ZWaveProbeApp;

using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Transport;
using ZWaveProbeApp::Namotion.ZWave.Probe;

namespace Namotion.ZWave.Tests.Probe;

public class ReadOnlyGuardTransportTests
{
    [Fact]
    public async Task WhenSendDataCarriesAGet_ThenItIsWrittenAndRecorded()
    {
        // Arrange
        var (stream, inner, sent) = await OpenGuardAsync(20);
        var frame = SendData(20, new SwitchBinaryGet().Encode(1));

        // Act
        await stream.WriteAsync(frame);

        // Assert
        Assert.Equal(frame, inner.ToArray());
        Assert.Equal([new SentFrame(20, "SwitchBinaryGet [2502]")], sent);
    }

    [Fact]
    public async Task WhenSendDataCarriesANotificationGet_ThenItIsWritten()
    {
        // Arrange
        var (stream, inner, sent) = await OpenGuardAsync(20);
        var frame = SendData(20, new NotificationGet { V1AlarmType = 0, NotificationType = NotificationType.AccessControl, Event = 0 }.Encode(8));

        // Act
        await stream.WriteAsync(frame);

        // Assert
        Assert.Equal(frame, inner.ToArray());
        Assert.Single(sent);
    }

    [Fact]
    public async Task WhenSendDataCarriesASet_ThenNothingIsWritten()
    {
        // Arrange
        var (stream, inner, sent) = await OpenGuardAsync(20);
        var frame = SendData(20, new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }.Encode(1));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(frame));
        Assert.Empty(inner.ToArray());
        Assert.Empty(sent);
    }

    [Fact]
    public async Task WhenSendDataCarriesAnAssociationSet_ThenNothingIsWritten()
    {
        // Arrange
        var (stream, inner, sent) = await OpenGuardAsync(20);
        var association = SendData(20, new AssociationSet { GroupingIdentifier = 1, NodeId = new byte[] { 1 } }.Encode(2));
        var multiChannelAssociation = SendData(20, new MultiChannelAssociationSet { Payload = new byte[] { 1, 0x00, 1, 0 } }.Encode(3));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(association));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(multiChannelAssociation));
        Assert.Empty(inner.ToArray());
        Assert.Empty(sent);
    }

    [Fact]
    public async Task WhenAGetGoesToANodeThatIsNotInterviewed_ThenNothingIsWritten()
    {
        // Arrange
        var (stream, inner, _) = await OpenGuardAsync(20);
        var frame = SendData(9, [(byte)ZWaveCommandClassId.NoOperation]);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(frame));
        Assert.Empty(inner.ToArray());
    }

    [Fact]
    public async Task WhenAMultiChannelSetIsSent_ThenNothingIsWritten()
    {
        // Arrange
        var (stream, inner, _) = await OpenGuardAsync(20);
        var set = new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }.Encode(1);
        var encapsulated = new MultiChannelCmdEncap
        {
            SourceEndPoint = 0,
            DestinationEndPoint = 1,
            BitAddress = false,
            EncapsulatedCommandClass = (ZWaveCommandClassId)set[0],
            EncapsulatedCommand = set[1],
            Parameter = set.AsMemory(2)
        }.Encode(MultiChannelCmdEncap.MinimumVersion);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(SendData(20, encapsulated)));
        Assert.Empty(inner.ToArray());
    }

    [Theory]
    [InlineData(0x7A, 0x03, "FirmwareUpdateMdRequestGet")]
    [InlineData(0x7A, 0x0A, "FirmwareUpdateMdPrepareGet")]
    [InlineData(0x98, 0xC1, "SecurityMessageEncapsulationNonceGet")]
    [InlineData(0x9F, 0x04, "Security2KexGet")]
    [InlineData(0x73, 0x05, "PowerlevelTestNodeGet")]
    public async Task WhenSendDataCarriesACommandWhoseNameEndsInGetButThatTheInterviewDoesNotSend_ThenNothingIsWritten(byte commandClass, byte command, string typeName)
    {
        // Arrange
        var (stream, inner, sent) = await OpenGuardAsync(20);
        byte[] bytes = [commandClass, command, .. new byte[24]];
        Assert.Equal(typeName, ZWaveCommandDecoder.Decode(bytes).GetType().Name);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(SendData(20, bytes)));
        Assert.Empty(inner.ToArray());
        Assert.Empty(sent);
    }

    [Theory]
    [InlineData(0x98, 0x02)]
    [InlineData(0x9F, 0x0D)]
    [InlineData(0x7A, 0x01)]
    public async Task WhenSendDataCarriesASecurityOrFirmwareUpdateCommand_ThenNothingIsWrittenAlsoInsideMultiChannel(byte commandClass, byte command)
    {
        // Arrange
        var (stream, inner, _) = await OpenGuardAsync(20);
        byte[] encapsulated = [(byte)ZWaveCommandClassId.MultiChannel, MultiChannelCmdEncap.CommandId, 0x00, 0x01, commandClass, command];

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(SendData(20, [commandClass, command])));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(SendData(20, encapsulated)));
        Assert.Empty(inner.ToArray());
    }

    [Fact]
    public async Task WhenSendDataCarriesAGetTheInterviewDoesNotSend_ThenNothingIsWritten()
    {
        // Arrange
        var (stream, inner, _) = await OpenGuardAsync(20);
        var frame = SendData(20, new ConfigurationGet { ParameterNumber = 1 }.Encode(1));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(frame));
        Assert.Empty(inner.ToArray());
    }

    [Fact]
    public async Task WhenAGetIsSupervised_ThenNothingIsWritten()
    {
        // Arrange
        var (stream, inner, _) = await OpenGuardAsync(20);
        var get = new SwitchBinaryGet().Encode(1);
        var frame = SendData(20, new SupervisionGet { SessionId = 1, StatusUpdates = false, EncapsulatedCommandBytes = get }.Encode(2));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(frame));
        Assert.Empty(inner.ToArray());
    }

    [Fact]
    public async Task WhenSendDataCarriesASupervisionReportOrWakeUpNoMoreInformation_ThenItIsWritten()
    {
        // Arrange
        var (stream, inner, sent) = await OpenGuardAsync(20);
        var report = SendData(20, new SupervisionReport { SessionId = 1, MoreStatusUpdates = false, WakeUpRequest = false, Status = SupervisionStatus.Success, Duration = 0 }.Encode(2));
        var noMoreInformation = SendData(20, new WakeUpNoMoreInformation().Encode(1));

        // Act
        await stream.WriteAsync(report);
        await stream.WriteAsync(noMoreInformation);

        // Assert
        Assert.Equal([.. report, .. noMoreInformation], inner.ToArray());
        Assert.Equal(2, sent.Count);
    }

    [Fact]
    public async Task WhenAnUnknownFunctionIsWritten_ThenNothingIsWritten()
    {
        // Arrange
        var (stream, inner, _) = await OpenGuardAsync(20);

        // SetDefault (0x42) resets the controller.
        var frame = Frame(0x42, []);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await stream.WriteAsync(frame));
        Assert.Empty(inner.ToArray());
    }

    private static async Task<(Stream Stream, MemoryStream Inner, List<SentFrame> Sent)> OpenGuardAsync(params byte[] allowedNodeIds)
    {
        var inner = new MemoryStream();
        var sent = new List<SentFrame>();
        var transport = new ReadOnlyGuardTransport(new StreamTransport(inner), allowedNodeIds.ToHashSet(), sent.Add);
        return (await transport.OpenAsync(CancellationToken.None), inner, sent);
    }

    private static byte[] SendData(byte nodeId, byte[] command) => Frame(0x13, [nodeId, (byte)command.Length, .. command, 0x25, 0x01]);

    private static byte[] Frame(byte function, byte[] payload)
    {
        byte[] frame = [0x01, (byte)(payload.Length + 3), 0x00, function, .. payload, 0x00];
        frame[^1] = frame.AsSpan(1, frame.Length - 2).ToArray().Aggregate((byte)0xFF, (checksum, value) => (byte)(checksum ^ value));
        return frame;
    }

    private sealed class StreamTransport(Stream stream) : IZWaveTransport
    {
        public ValueTask<Stream> OpenAsync(CancellationToken cancellationToken) => ValueTask.FromResult(stream);
    }
}
