using Namotion.Interceptor.Testing;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Diagnostics;

public class NodeLinkStateTests
{
    private const byte RssiNotAvailable = 127;

    [Theory]
    [InlineData(ZWaveTransmitStatus.Ok, 1, 0)]
    [InlineData(ZWaveTransmitStatus.NoAck, 0, 1)]
    [InlineData(ZWaveTransmitStatus.Fail, 0, 1)]
    [InlineData(ZWaveTransmitStatus.NoRoute, 0, 1)]
    [InlineData(ZWaveTransmitStatus.NotIdle, 0, 1)]
    public async Task WhenATransmissionCompletes_ThenItIsCountedByItsStatus(ZWaveTransmitStatus status, long expectedTransmits, long expectedFailures)
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        var changes = CountEvents(controller);

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, status, null)));

        // Assert
        var statistics = link.Snapshot;
        Assert.Equal(expectedTransmits, statistics.TransmitCount);
        Assert.Equal(expectedFailures, statistics.TransmitFailureCount);
        Assert.Equal(status, statistics.LastTransmitStatus);
        Assert.Single(changes);
    }

    // Per transmission the acknowledgment signal strength of its report, 127 for not available; null is a callback without report.
    public static TheoryData<int?[], int> SignalStrengthSequences => new()
    {
        // Averaged and rounded to even.
        { [-70, -80], -72 },
        // A saturated receiver replaces the average, and the next measured value starts fresh.
        { [-70, 126], 126 },
        { [-70, 126, -60], -60 },
        // No signal detected replaces the average.
        { [-70, 125], 125 },
        // No value keeps the average.
        { [-70, 127, null], -70 }
    };

    [Theory]
    [MemberData(nameof(SignalStrengthSequences))]
    public async Task WhenReportsArrive_ThenTheSignalStrengthCombinesTheirValues(int?[] reports, int expected)
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;

        // Act
        foreach (var ackRssi in reports)
        {
            TransmitReport? report = ackRssi is { } value ? CreateReport((sbyte)value) : null;
            await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, report)));
        }

        // Assert
        Assert.Equal(new ZWaveRssi((sbyte)expected), link.Snapshot.SignalStrength);
    }

    [Fact]
    public async Task WhenRoutesAreReported_ThenTheRouteInstanceIsKeptUntilTheRouteChanges()
    {
        // Arrange
        await using var controller = await ConnectWithLinkDiagnosticsAsync(CreateSimulator());
        var link = controller.Nodes[20].Link!;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5, 7))));
        var first = link.Snapshot.Route;

        // Act
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-71, 5, 7))));
        var repeated = link.Snapshot.Route;
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.Ok, CreateReport(-70, 5))));

        // Assert
        Assert.NotNull(first);
        Assert.Equal<byte>([5, 7], first.Repeaters);
        Assert.Same(first, repeated);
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
        Assert.Same(changes[0], changes[^1]);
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
        await OnDispatchLoopAsync(controller, () => link.OnTransmitted(new SendDataResult(true, ZWaveTransmitStatus.NoAck, new TransmitReport(SimulatedController.CreateTransmitReport(RssiNotAvailable, (5, 7), 5, 7), isAcknowledged: true))));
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

    private static TransmitReport CreateReport(sbyte ackRssi, params byte[] repeaters) =>
        new(SimulatedController.CreateTransmitReport(unchecked((byte)ackRssi), repeaters), isAcknowledged: true);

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
