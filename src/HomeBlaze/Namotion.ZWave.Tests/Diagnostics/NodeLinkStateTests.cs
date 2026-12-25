using Namotion.Interceptor.Testing;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Diagnostics;

public class NodeLinkStateTests
{
    private const byte RssiNotAvailable = 127;

    [Fact]
    public void WhenTheTransmissionIsAcknowledged_ThenOneTransmitIsCountedAndTheStatusIsSet()
    {
        // Arrange
        var changes = 0;
        var link = new NodeLinkState(() => changes++);

        // Act
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, null));

        // Assert
        var statistics = link.Snapshot;
        Assert.Equal(1, statistics.TransmitCount);
        Assert.Equal(0, statistics.TransmitFailureCount);
        Assert.Equal(ZWaveTransmitStatus.Ok, statistics.LastTransmitStatus);
        Assert.Equal(1, changes);
    }

    [Theory]
    [InlineData(ZWaveTransmitStatus.NoAck)]
    [InlineData(ZWaveTransmitStatus.Fail)]
    [InlineData(ZWaveTransmitStatus.NoRoute)]
    [InlineData(ZWaveTransmitStatus.NotIdle)]
    public void WhenTheTransmissionFails_ThenOneFailureIsCounted(ZWaveTransmitStatus status)
    {
        // Arrange
        var changes = 0;
        var link = new NodeLinkState(() => changes++);

        // Act
        link.OnTransmitted(new SendDataResult(true, status, null));

        // Assert
        var statistics = link.Snapshot;
        Assert.Equal(0, statistics.TransmitCount);
        Assert.Equal(1, statistics.TransmitFailureCount);
        Assert.Equal(status, statistics.LastTransmitStatus);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void WhenNothingHappened_ThenTheSnapshotIsEmpty()
    {
        // Arrange
        var link = new NodeLinkState(() => { });

        // Act
        var statistics = link.Snapshot;

        // Assert
        Assert.Equal(default, statistics);
    }

    [Fact]
    public void WhenTwoMeasuredSignalStrengthsArrive_ThenTheyAreAveragedAndRoundedToEven()
    {
        // Arrange
        var link = new NodeLinkState(() => { });

        // Act
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70)));
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-80)));

        // Assert
        Assert.Equal(new ZWaveRssi(-72), link.Snapshot.SignalStrength);
    }

    [Fact]
    public void WhenTheReceiverIsSaturated_ThenTheValueReplacesTheAverageAndTheNextMeasuredValueStartsFresh()
    {
        // Arrange
        var link = new NodeLinkState(() => { });
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70)));

        // Act
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(126)));
        var saturated = link.Snapshot.SignalStrength;
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-60)));

        // Assert
        Assert.True(saturated?.IsReceiverSaturated);
        Assert.Equal(new ZWaveRssi(-60), link.Snapshot.SignalStrength);
    }

    [Fact]
    public void WhenNoSignalIsDetected_ThenTheValueReplacesTheAverage()
    {
        // Arrange
        var link = new NodeLinkState(() => { });
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70)));

        // Act
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(125)));

        // Assert
        Assert.True(link.Snapshot.SignalStrength?.IsNoSignalDetected);
    }

    [Fact]
    public void WhenTheReportHasNoAcknowledgmentSignalStrength_ThenTheAverageIsKept()
    {
        // Arrange
        var link = new NodeLinkState(() => { });
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70)));

        // Act
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(null)));
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, null));

        // Assert
        Assert.Equal(new ZWaveRssi(-70), link.Snapshot.SignalStrength);
    }

    [Fact]
    public void WhenTheSameRouteIsReportedTwice_ThenTheRouteInstanceIsKept()
    {
        // Arrange
        var link = new NodeLinkState(() => { });
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5, 7)));
        var first = link.Snapshot.Route;

        // Act
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-71, 5, 7)));

        // Assert
        Assert.NotNull(first);
        Assert.Equal<byte>([5, 7], first.Repeaters);
        Assert.Same(first, link.Snapshot.Route);
    }

    [Fact]
    public void WhenAnotherRouteIsReported_ThenTheRouteIsReplaced()
    {
        // Arrange
        var link = new NodeLinkState(() => { });
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5, 7)));

        // Act
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5)));

        // Assert
        Assert.Equal<byte>([5], link.Snapshot.Route!.Repeaters);
    }

    [Fact]
    public void WhenCommandsFailOrTimeOutAndFramesArrive_ThenEachIsCounted()
    {
        // Arrange
        var changes = 0;
        var link = new NodeLinkState(() => changes++);

        // Act
        link.OnCommandFailed();
        link.OnResponseTimeout();
        link.OnResponseTimeout();
        link.OnReceived(isMalformed: false);
        link.OnReceived(isMalformed: true);

        // Assert
        var statistics = link.Snapshot;
        Assert.Equal(1, statistics.CommandFailureCount);
        Assert.Equal(2, statistics.ResponseTimeoutCount);
        Assert.Equal(2, statistics.ReceivedCount);
        Assert.Equal(1, statistics.ReceiveErrorCount);
        Assert.Equal(5, changes);
    }

    [Fact]
    public void WhenTheRouteAndTheNeighborsAreRead_ThenTheyAreSet()
    {
        // Arrange
        var changes = 0;
        var link = new NodeLinkState(() => changes++);
        var route = new ZWaveRoute(ZWaveRouteKind.LastWorking, [3], ZWaveRouteSpeed.Speed100K);
        var time = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        // Act
        link.OnRouteRead(route, time);
        link.OnNeighborsRead([2, 3, 9], time.AddSeconds(1));

        // Assert
        var statistics = link.Snapshot;
        Assert.Same(route, statistics.Route);
        Assert.Equal(time.AddSeconds(1), statistics.LastReadTime);
        Assert.Equal<byte>([2, 3, 9], statistics.Neighbors!.Value);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void WhenNoRouteIsKnown_ThenTheRouteIsClearedAndTheReadTimeIsSet()
    {
        // Arrange
        var link = new NodeLinkState(() => { });
        link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5)));
        var time = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.FromHours(1));

        // Act
        link.OnRouteRead(null, time);

        // Assert
        Assert.Null(link.Snapshot.Route);
        Assert.Equal(time, link.Snapshot.LastReadTime);
    }

    [Fact]
    public async Task WhenTheOptionIsOff_ThenTheNodeHasNoLinkStatistics()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(controller.Nodes[20].LinkStatistics);
        Assert.Null(controller.Nodes[20].Link);
    }

    [Fact]
    public async Task WhenTheOptionIsOn_ThenTheNodeStartsWithEmptyLinkStatistics()
    {
        // Arrange
        var simulator = CreateSimulator();

        // Act
        await using var controller = await ConnectWithLinkDiagnosticsAsync(simulator);

        // Assert
        Assert.Equal(default(ZWaveLinkStatistics), controller.Nodes[20].LinkStatistics);
    }

    [Fact]
    public async Task WhenThreeChangesHappenInOneDispatchTurn_ThenOneEventIsRaised()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectWithLinkDiagnosticsAsync(simulator);
        var node = controller.Nodes[20];
        var events = new List<ZWaveLinkStatisticsChangedEventArgs>();
        long? countSeenByHandler = null;
        controller.LinkStatisticsChanged += (_, args) =>
        {
            events.Add(args);
            countSeenByHandler = args.Node.LinkStatistics?.ReceivedCount;
        };

        // Act
        await controller.Network.InvokeAsync(() =>
        {
            node.Link!.OnReceived(isMalformed: false);
            node.Link.OnReceived(isMalformed: false);
            node.Link.OnReceived(isMalformed: false);
        }).WaitAsync(TestTimeouts.Default);

        // The event was queued during the first work item, so it ran before this one.
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Assert
        var args = Assert.Single(events);
        Assert.Same(node, args.Node);
        Assert.Equal(3, countSeenByHandler);
    }

    [Fact]
    public async Task WhenChangesHappenInTwoDispatchTurns_ThenTwoEventsAreRaisedWithTheCachedArguments()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectWithLinkDiagnosticsAsync(simulator);
        var node = controller.Nodes[20];
        var events = new List<ZWaveLinkStatisticsChangedEventArgs>();
        controller.LinkStatisticsChanged += (_, args) => events.Add(args);

        // Act
        await controller.Network.InvokeAsync(() => node.Link!.OnCommandFailed()).WaitAsync(TestTimeouts.Default);
        await controller.Network.InvokeAsync(() => node.Link!.OnCommandFailed()).WaitAsync(TestTimeouts.Default);
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, events.Count);
        Assert.Same(events[0], events[1]);
    }

    // Without routes and neighbors, which the connect would read in the background.
    private static SimulatedController CreateSimulator()
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        simulator.Unlist(FunctionId.GetPriorityRoute, FunctionId.GetRoutingInfo);
        return simulator;
    }

    private static Task<ZWaveController> ConnectWithLinkDiagnosticsAsync(SimulatedController simulator) =>
        simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

    private static TransmitReport CreateReport(sbyte? ackRssi, params byte[] repeaters)
    {
        var report = new byte[TransmitReport.MinimumLength];
        report[2] = (byte)repeaters.Length;
        report[3] = ackRssi is { } value ? (byte)value : RssiNotAvailable;
        repeaters.CopyTo(report, 11);
        return new TransmitReport(report, isAcknowledged: true);
    }
}
