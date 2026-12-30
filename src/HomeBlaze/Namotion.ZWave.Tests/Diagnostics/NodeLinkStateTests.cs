using Namotion.Interceptor.Testing;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Diagnostics;

public class NodeLinkStateTests
{
    private const byte RssiNotAvailable = 127;

    [Fact]
    public async Task WhenTheTransmissionIsAcknowledged_ThenOneTransmitIsCountedAndTheStatusIsSet()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        var changes = CountEvents(controller);

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, null)));

        // Assert
        var statistics = link.Snapshot;
        Assert.Equal(1, statistics.TransmitCount);
        Assert.Equal(0, statistics.TransmitFailureCount);
        Assert.Equal(ZWaveTransmitStatus.Ok, statistics.LastTransmitStatus);
        Assert.Single(changes);
    }

    [Theory]
    [InlineData(ZWaveTransmitStatus.NoAck)]
    [InlineData(ZWaveTransmitStatus.Fail)]
    [InlineData(ZWaveTransmitStatus.NoRoute)]
    [InlineData(ZWaveTransmitStatus.NotIdle)]
    public async Task WhenTheTransmissionFails_ThenOneFailureIsCounted(ZWaveTransmitStatus status)
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        var changes = CountEvents(controller);

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, status, null)));

        // Assert
        var statistics = link.Snapshot;
        Assert.Equal(0, statistics.TransmitCount);
        Assert.Equal(1, statistics.TransmitFailureCount);
        Assert.Equal(status, statistics.LastTransmitStatus);
        Assert.Single(changes);
    }

    [Fact]
    public async Task WhenTwoMeasuredSignalStrengthsArrive_ThenTheyAreAveragedAndRoundedToEven()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70))));
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-80))));

        // Assert
        Assert.Equal(new ZWaveRssi(-72), link.Snapshot.SignalStrength);
    }

    [Fact]
    public async Task WhenTheReceiverIsSaturated_ThenTheValueReplacesTheAverageAndTheNextMeasuredValueStartsFresh()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70))));

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(126))));
        var saturated = link.Snapshot.SignalStrength;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-60))));

        // Assert
        Assert.True(saturated?.IsReceiverSaturated);
        Assert.Equal(new ZWaveRssi(-60), link.Snapshot.SignalStrength);
    }

    [Fact]
    public async Task WhenNoSignalIsDetected_ThenTheValueReplacesTheAverage()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70))));

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(125))));

        // Assert
        Assert.True(link.Snapshot.SignalStrength?.IsNoSignalDetected);
    }

    [Fact]
    public async Task WhenTheReportHasNoAcknowledgmentSignalStrength_ThenTheAverageIsKept()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70))));

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(null))));
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, null)));

        // Assert
        Assert.Equal(new ZWaveRssi(-70), link.Snapshot.SignalStrength);
    }

    [Fact]
    public async Task WhenTheSameRouteIsReportedTwice_ThenTheRouteInstanceIsKept()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5, 7))));
        var first = link.Snapshot.Route;

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-71, 5, 7))));

        // Assert
        Assert.NotNull(first);
        Assert.Equal<byte>([5, 7], first.Repeaters);
        Assert.Same(first, link.Snapshot.Route);
    }

    [Fact]
    public async Task WhenAnotherRouteIsReported_ThenTheRouteIsReplaced()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5, 7))));

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5))));

        // Assert
        Assert.Equal<byte>([5], link.Snapshot.Route!.Repeaters);
    }

    [Fact]
    public async Task WhenCommandsFailOrTimeOutAndFramesArrive_ThenEachIsCounted()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        var changes = CountEvents(controller);

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnCommandFailed());
        await OnDispatchLoopAsync(controller, () => link.OnResponseTimeout());
        await OnDispatchLoopAsync(controller, () => link.OnResponseTimeout());
        await OnDispatchLoopAsync(controller, () => link.OnReceived(isMalformed: false));
        await OnDispatchLoopAsync(controller, () => link.OnReceived(isMalformed: true));

        // Assert
        var statistics = link.Snapshot;
        Assert.Equal(1, statistics.CommandFailureCount);
        Assert.Equal(2, statistics.ResponseTimeoutCount);
        Assert.Equal(2, statistics.ReceivedCount);
        Assert.Equal(1, statistics.ReceiveErrorCount);
        Assert.Equal(5, changes.Count);
    }

    [Fact]
    public async Task WhenTheRouteAndTheNeighborsAreRead_ThenTheyAreSet()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        var changes = CountEvents(controller);
        var route = new ZWaveRoute([3], ZWaveRouteSpeed.Speed100K);
        var time = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnRouteRead(route, time));
        await OnDispatchLoopAsync(controller, () => link.OnNeighborsRead([2, 3, 9], time.AddSeconds(1)));

        // Assert
        var statistics = link.Snapshot;
        Assert.Same(route, statistics.Route);
        Assert.Equal(time.AddSeconds(1), statistics.LastReadTime);
        Assert.Equal<byte>([2, 3, 9], statistics.Neighbors!.Value);
        Assert.Equal(2, changes.Count);
    }

    [Fact]
    public async Task WhenNoRouteIsKnown_ThenTheRouteIsClearedAndTheReadTimeIsSet()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5))));
        var time = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.FromHours(1));

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnRouteRead(null, time));

        // Assert
        Assert.Null(link.Snapshot.Route);
        Assert.Equal(time, link.Snapshot.LastReadTime);
    }

    [Fact]
    public async Task WhenAReportHasAFailedHop_ThenItIsTheLastFailedHopUntilAReportWithoutOne()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.NoAck, CreateReport(null, failedHop: (5, 7), 5, 7))));
        var failed = link.Snapshot;
        await OnDispatchLoopAsync(controller, () => link.OnRouteRead(new ZWaveRoute([5], ZWaveRouteSpeed.Speed100K), DateTimeOffset.UnixEpoch));
        var afterRead = link.Snapshot;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5, 7))));

        // Assert
        Assert.Equal(((byte)5, (byte)7), failed.LastFailedHop);
        Assert.Equal<byte>([5, 7], failed.Route!.Repeaters);
        Assert.Equal(((byte)5, (byte)7), afterRead.LastFailedHop);
        Assert.Null(link.Snapshot.LastFailedHop);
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
        var events = CountEvents(controller);
        long? countSeenByHandler = null;
        controller.LinkStatisticsChanged += (_, args) => countSeenByHandler = args.Node.LinkStatistics?.ReceivedCount;

        // Act
        await OnDispatchLoopAsync(controller, () =>
        {
            node.Link!.OnReceived(isMalformed: false);
            node.Link.OnReceived(isMalformed: false);
            node.Link.OnReceived(isMalformed: false);
        });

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
        var events = CountEvents(controller);

        // Act
        await OnDispatchLoopAsync(controller, () => node.Link!.OnCommandFailed());
        await OnDispatchLoopAsync(controller, () => node.Link!.OnCommandFailed());

        // Assert
        Assert.Equal(2, events.Count);
        Assert.Same(events[0], events[1]);
    }

    [Fact]
    public async Task WhenTheDispatchLoopChangesTheStatisticsWhileAnotherThreadReadsThem_ThenEverySnapshotIsConsistent()
    {
        // Arrange
        const int Changes = 20_000;
        const int Reads = 200_000;
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        var noAck = new SendDataResult(true, ZWaveTransmitStatus.NoAck, null);
        var ok = new SendDataResult(true, ZWaveTransmitStatus.Ok, null);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var reader = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            started.Task.Wait(TestTimeouts.Default);
            var inconsistent = 0;
            for (var read = 0; read < Reads; read++)
            {
                // A failed attempt is followed by an acknowledged one, so a failure count ahead of the transmit count
                // goes with the status NoAck and an equal one with Ok.
                var statistics = link.Snapshot;
                var isFailureAhead = statistics.TransmitFailureCount == statistics.TransmitCount + 1;
                var isEqual = statistics.TransmitFailureCount == statistics.TransmitCount;
                if (!(isFailureAhead && statistics.LastTransmitStatus == ZWaveTransmitStatus.NoAck) &&
                    !(isEqual && statistics.LastTransmitStatus is null or ZWaveTransmitStatus.Ok))
                {
                    inconsistent++;
                }
            }

            return inconsistent;
        });
        await controller.Network.InvokeAsync(() =>
        {
            started.TrySetResult();
            for (var change = 0; change < Changes; change++)
            {
                link.OnTransmitted(noAck);
                link.OnTransmitted(ok);
            }
        }).WaitAsync(TestTimeouts.Default);
        var inconsistentSnapshots = await reader.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, inconsistentSnapshots);
        Assert.Equal(Changes, link.Snapshot.TransmitFailureCount);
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

    private static TransmitReport CreateReport(sbyte? ackRssi, params byte[] repeaters) => CreateReport(ackRssi, failedHop: null, repeaters);

    private static TransmitReport CreateReport(sbyte? ackRssi, (byte LastWorking, byte FirstFailed)? failedHop, params byte[] repeaters)
    {
        var report = new byte[TransmitReport.MinimumLength + 2];
        report[2] = (byte)repeaters.Length;
        report[3] = ackRssi is { } value ? (byte)value : RssiNotAvailable;
        repeaters.CopyTo(report, 11);
        if (failedHop is var (lastWorking, firstFailed))
        {
            report[17] = lastWorking;
            report[18] = firstFailed;
        }

        return new TransmitReport(report, isAcknowledged: true);
    }

    // Runs the work on the dispatch loop, as the network does, and then an empty work item, so that the event it queued ran.
    private static async Task OnDispatchLoopAsync(ZWaveController controller, Action work)
    {
        await controller.Network.InvokeAsync(work).WaitAsync(TestTimeouts.Default);
        await controller.Network.InvokeAsync(static () => { }).WaitAsync(TestTimeouts.Default);
    }

    private static List<ZWaveLinkStatisticsChangedEventArgs> CountEvents(ZWaveController controller)
    {
        var events = new List<ZWaveLinkStatisticsChangedEventArgs>();
        controller.LinkStatisticsChanged += (_, args) => events.Add(args);
        return events;
    }
}
