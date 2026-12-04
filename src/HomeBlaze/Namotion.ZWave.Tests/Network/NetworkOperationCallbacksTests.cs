using Microsoft.Extensions.Logging.Abstractions;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

/// <summary>Which callbacks belong to an operation, and which of them answer its STOP.</summary>
public class NetworkOperationCallbacksTests
{
    private const byte Function = FunctionId.RemoveNodeFromNetwork;

    private readonly byte _startId = NetworkOperationCallbackIds.Next();
    private readonly NetworkOperationCallbacks _callbacks;

    public NetworkOperationCallbacksTests()
    {
        _callbacks = new NetworkOperationCallbacks(Function, _startId, NullLogger.Instance);
    }

    [Fact]
    public void WhenAFrameBelongsToAnotherOperation_ThenItIsIgnored()
    {
        // Act & Assert
        Assert.Null(Accept((byte)(_startId % 255 + 1), SimulatedNetworkManagement.NodeFound));
        Assert.Null(Accept(0, SimulatedNetworkManagement.NodeFound));
        Assert.Null(_callbacks.Accept(new DataFrame(FrameType.Request, FunctionId.AddNodeToNetwork, [_startId, SimulatedNetworkManagement.NodeFound])));
        Assert.Null(_callbacks.Accept(new DataFrame(FrameType.Request, Function, [_startId])));
        Assert.Null(_callbacks.Accept(new DataFrame(FrameType.Request, Function, [])));
    }

    [Fact]
    public void WhenAFrameIsRepeated_ThenOnlyAnIdenticalOneIsIgnored()
    {
        // Act
        var first = Accept(_startId, SimulatedNetworkManagement.EndNode, 20);
        var repeated = Accept(_startId, SimulatedNetworkManagement.EndNode, 20);
        var changed = Accept(_startId, SimulatedNetworkManagement.EndNode, 21);

        // Assert
        Assert.True(first is { IsNodeReport: true, IsDeviceProgress: true, HasStopId: false });
        Assert.Null(repeated);
        Assert.NotNull(changed);
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork, SimulatedNetworkManagement.ProtocolDone, false)]
    [InlineData(FunctionId.RemoveNodeFromNetwork, SimulatedNetworkManagement.ProtocolDone, true)]
    [InlineData(FunctionId.AddNodeToNetwork, SimulatedNetworkManagement.Done, true)]
    [InlineData(FunctionId.AddNodeToNetwork, SimulatedNetworkManagement.Failed, true)]
    [InlineData(FunctionId.RemoveNodeFromNetwork, SimulatedNetworkManagement.NodeFound, false)]
    public void WhenAStatusIsChecked_ThenTheReservedOneAnswersAStopOnlyWhileRemoving(byte function, byte status, bool isAnswer)
    {
        // Arrange
        var callbacks = new NetworkOperationCallbacks(function, _startId, NullLogger.Instance);

        // Act & Assert
        Assert.Equal(isAnswer, callbacks.IsStopAnswer(status));
    }

    [Fact]
    public void WhenAStopEnds_ThenOnlyItsAnswersAreIgnoredAndItsIdStillMarksProgress()
    {
        // Arrange
        var firstStopId = _callbacks.BeginStop();
        _callbacks.EndStop();
        var secondStopId = _callbacks.BeginStop();

        // Act
        var answerToTheFirst = Accept(firstStopId, SimulatedNetworkManagement.Done);
        var progress = Accept(firstStopId, SimulatedNetworkManagement.NodeFound);
        var answerToTheSecond = Accept(secondStopId, SimulatedNetworkManagement.Done);
        var doneOfTheStart = Accept(_startId, SimulatedNetworkManagement.Done);

        // Assert
        Assert.NotEqual(firstStopId, secondStopId);
        Assert.Null(answerToTheFirst);
        Assert.True(progress is { IsDeviceProgress: true, HasStopId: false });
        Assert.True(answerToTheSecond is { HasStopId: true });
        Assert.True(doneOfTheStart is { HasStopId: false });
    }

    [Fact]
    public void WhenCallbackIdsAreCreated_ThenNoneIsZeroAndNeighborsDiffer()
    {
        // Act: other tests create IDs at the same time, so two IDs in a row here are only equal after 255 of them.
        var callbackIds = Enumerable.Range(0, 2000).Select(_ => NetworkOperationCallbackIds.Next()).ToArray();

        // Assert
        Assert.DoesNotContain((byte)0, callbackIds);
        Assert.True(callbackIds.Zip(callbackIds.Skip(1)).Count(pair => pair.First == pair.Second) < 5);
    }

    private OperationCallback? Accept(byte callbackId, byte status, params byte[] data) =>
        _callbacks.Accept(new DataFrame(FrameType.Request, Function, [callbackId, status, .. data]));
}
