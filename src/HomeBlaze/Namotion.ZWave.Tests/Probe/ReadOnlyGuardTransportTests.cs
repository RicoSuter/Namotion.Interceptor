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
