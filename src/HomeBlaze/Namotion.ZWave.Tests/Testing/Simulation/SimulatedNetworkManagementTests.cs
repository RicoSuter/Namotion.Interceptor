using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>Talks to the simulated controller over its raw serial line, as the driver would.</summary>
public class SimulatedNetworkManagementTests
{
    [Fact]
    public async Task WhenTheHostDisconnectsInAMode_ThenTheModeStaysOnUntilItsOwnStop()
    {
        // Arrange
        var simulator = new SimulatedController();
        var first = await simulator.OpenAsync(CancellationToken.None);
        var started = await RequestAsync(first, FunctionId.AddNodeToNetwork, 0xC1, 0x42);
        await first.DisposeAsync();

        // Act
        await using var second = await simulator.OpenAsync(CancellationToken.None);
        await RequestAsync(second, FunctionId.RemoveNodeFromNetwork, 0xC5, 0x00);
        var modeAfterOtherStop = simulator.Management.Mode;
        var stopped = await RequestAsync(second, FunctionId.AddNodeToNetwork, 0xC5, 0x00);

        // Assert
        Assert.Equal(new byte[] { 0x42, SimulatedNetworkManagement.LearnReady }, Assert.Single(started).Payload);
        Assert.Equal(SimulatedControllerMode.Adding, modeAfterOtherStop);
        Assert.Empty(stopped);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Fact]
    public async Task WhenAStopHasACallbackId_ThenItIsAnsweredWithThatIdAndTheReportedNodeId()
    {
        // Arrange
        var simulator = new SimulatedController();
        await using var stream = await simulator.OpenAsync(CancellationToken.None);
        await RequestAsync(stream, FunctionId.AddNodeToNetwork, 0xC1, 0x42);

        // Act
        simulator.Management.SendNodeId(24);
        var frames = await RequestAsync(stream, FunctionId.AddNodeToNetwork, 0xC5, 0x43);

        // Assert
        Assert.Equal(new byte[] { 0x42, SimulatedNetworkManagement.EndNode, 24, 4, 0x04, 0x10, 0x01, 0x25 }, frames[0].Payload);
        Assert.Equal(new byte[] { 0x43, SimulatedNetworkManagement.Done, 24 }, frames[1].Payload);
    }

    [Fact]
    public async Task WhenTheNodeListChanges_ThenOnlyTheNextReadSeesIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24)) { InvalidNodeLists = 1 };
        simulator.SetNetworkNodes(20);
        await using var stream = await simulator.OpenAsync(CancellationToken.None);

        // Act
        var invalid = await RequestAsync(stream, FunctionId.GetSerialApiInitData);
        var before = await RequestAsync(stream, FunctionId.GetSerialApiInitData);
        simulator.AddNetworkNode(24);
        simulator.RemoveNetworkNode(20);
        var after = await RequestAsync(stream, FunctionId.GetSerialApiInitData);

        // Assert
        Assert.Throws<ZWaveException>(() => StartupResponses.ParseNodeIds(Assert.Single(invalid).Payload));
        Assert.Equal(new byte[] { 1, 20 }, StartupResponses.ParseNodeIds(Assert.Single(before).Payload));
        Assert.Equal(new byte[] { 1, 24 }, StartupResponses.ParseNodeIds(Assert.Single(after).Payload));
    }

    [Theory]
    [InlineData(0x00, 2)]
    [InlineData(0x08, 1)]
    public async Task WhenAFailedNodeIsRemoved_ThenOnlyAnAcceptedRequestGetsItsCallback(byte response, int expectedFrames)
    {
        // Arrange
        var simulator = new SimulatedController();
        simulator.Management.FailedRemovalResponse = response;
        simulator.Management.FailedRemovalStatus = 1;
        simulator.Management.FailedNodeIds.Add(9);
        await using var stream = await simulator.OpenAsync(CancellationToken.None);

        // Act
        var isFailed = await RequestAsync(stream, FunctionId.IsFailedNode, 9);
        var frames = await RequestAsync(stream, FunctionId.RemoveFailedNode, 9, 0x42);

        // Assert
        Assert.Equal(new byte[] { 1 }, Assert.Single(isFailed).Payload);
        Assert.Equal(expectedFrames, frames.Count);
        Assert.Equal(new[] { response }, frames[0].Payload);
        Assert.All(frames.Skip(1), callback => Assert.Equal(new byte[] { 0x42, 1 }, callback.Payload));
    }

    [Fact]
    public async Task WhenTheReturnRouteFunctionsAreSwapped_ThenTheCallbackNamesTheOtherFunctionWithTheSameId()
    {
        // Arrange
        var simulator = new SimulatedController();
        simulator.Management.SwapsReturnRouteFunctions = true;
        await using var stream = await simulator.OpenAsync(CancellationToken.None);

        // Act
        var frames = await RequestAsync(stream, FunctionId.DeleteSucReturnRoute, 24, 0x42);

        // Assert
        Assert.Equal(FunctionId.AssignSucReturnRoute, frames[1].Function);
        Assert.Equal(new byte[] { 0x42, 0 }, frames[1].Payload);
    }

    [Theory]
    [InlineData(FakeAcknowledgement.Ack, true, true)]
    [InlineData(FakeAcknowledgement.Lost, false, true)]
    [InlineData(FakeAcknowledgement.Nak, false, false)]
    [InlineData(FakeAcknowledgement.NotReceived, false, false)]
    public async Task WhenARequestIsAcknowledged_ThenItIsExecutedUnlessItIsRejectedOrNotReceived(object acknowledgement, bool isAcknowledged, bool isExecuted)
    {
        // Arrange
        var simulator = new SimulatedController();
        simulator.Stick.AcknowledgementHandler = _ => (FakeAcknowledgement)acknowledgement;
        simulator.Management.ReportsReady = false;
        await using var stream = await simulator.OpenAsync(CancellationToken.None);

        // Act
        await stream.WriteAsync(FrameEncoder.Encode(FrameType.Request, FunctionId.AddNodeToNetwork, [0xC1, 0x42]));
        simulator.Stick.SendToHost(FrameHeader.Can);
        var kinds = await ReadUntilCancelAsync(stream);

        // Assert
        Assert.Equal(isAcknowledged, kinds.Any(frame => frame.Kind == FrameKind.Ack));
        Assert.Equal(isExecuted ? SimulatedControllerMode.Adding : SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    // Writes a request and returns the frames that answer it and those sent before. The ACK of the SendDataAbort behind it,
    // which has no answer, ends the read.
    private static async Task<List<DataFrame>> RequestAsync(Stream stream, byte function, params byte[] payload)
    {
        await stream.WriteAsync(FrameEncoder.Encode(FrameType.Request, function, payload));
        await stream.WriteAsync(FrameEncoder.Encode(FrameType.Request, FunctionId.SendDataAbort, []));
        var frames = new List<DataFrame>();
        var parser = new FrameParser();
        var acknowledgements = 0;
        var buffer = new byte[256];
        while (acknowledgements < 2)
        {
            parser.Append(buffer.AsSpan(0, await stream.ReadAsync(buffer).AsTask().WaitAsync(TestTimeouts.Default)));
            while (parser.TryRead(out var frame))
            {
                if (frame.Kind == FrameKind.Ack)
                {
                    acknowledgements++;
                }
                else
                {
                    frames.Add(frame.Data);
                }
            }
        }

        return frames;
    }

    private static async Task<List<ParsedFrame>> ReadUntilCancelAsync(Stream stream)
    {
        var frames = new List<ParsedFrame>();
        var parser = new FrameParser();
        var buffer = new byte[256];
        while (frames.All(frame => frame.Kind != FrameKind.Can))
        {
            parser.Append(buffer.AsSpan(0, await stream.ReadAsync(buffer).AsTask().WaitAsync(TestTimeouts.Default)));
            while (parser.TryRead(out var frame))
            {
                frames.Add(frame);
            }
        }

        return frames;
    }
}
