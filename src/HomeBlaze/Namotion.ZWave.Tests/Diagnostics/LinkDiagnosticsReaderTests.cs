using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Diagnostics;

public class LinkDiagnosticsReaderTests
{
    // Binary Switch Set On, which neither the interview nor the reads send.
    private static readonly byte[] SwitchBinarySetOn = [(byte)ZWaveCommandClassId.SwitchBinary, SwitchBinarySet.CommandId, 0xFF];

    [Fact]
    public async Task WhenTheStickListsBothFunctions_ThenTheConnectReadsTheRouteAndTheNeighborsOfEveryNodeButItsOwn()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(5), SimulatedNodes.BinarySwitch(7));
        simulator.PriorityRoutes[5] = [5, 0x02, 2, 0x00, 7, 0x00, 0x02];
        simulator.PriorityRoutes[7] = [7, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        simulator.Neighbors[7] = [5];

        // Act
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);

        // Assert
        Assert.Equal(
            [(FunctionId.GetPriorityRoute, (byte)2), (FunctionId.GetRoutingInfo, (byte)2), (FunctionId.GetPriorityRoute, (byte)5),
             (FunctionId.GetRoutingInfo, (byte)5), (FunctionId.GetPriorityRoute, (byte)7), (FunctionId.GetRoutingInfo, (byte)7)],
            DiagnosticFrames(simulator));
        Assert.Equal(new byte[] { 0x00, 0x00 }, DiagnosticPayloads(simulator, FunctionId.GetRoutingInfo)[0][1..]);

        var node2 = controller.Nodes[2].LinkStatistics!.Value;
        Assert.Equal(new ZWaveRoute([], ZWaveRouteSpeed.Speed100K), node2.Route);
        Assert.Equal<byte>([1, 5, 7], node2.Neighbors!.Value);
        Assert.Equal(simulator.Time.GetUtcNow(), node2.LastReadTime);

        var node5 = controller.Nodes[5].LinkStatistics!.Value;
        Assert.Equal(new ZWaveRoute([2, 7], ZWaveRouteSpeed.Speed40K), node5.Route);
        Assert.Equal<byte>([1, 2, 7], node5.Neighbors!.Value);

        var node7 = controller.Nodes[7].LinkStatistics!.Value;
        Assert.Null(node7.Route);
        Assert.NotNull(node7.LastReadTime);
        Assert.Equal<byte>([5], node7.Neighbors!.Value);
        Assert.Null(controller.Nodes[SimulatedController.OwnNodeId].LinkStatistics!.Value.LastReadTime);
    }

    [Fact]
    public async Task WhenANodeReadsItsLinkDiagnostics_ThenBothAreReadAgainAndTheEventIsRaised()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        var node = controller.Nodes[2];
        var events = new List<ZWaveLinkStatisticsChangedEventArgs>();
        var routes = new List<ZWaveRoute?>();
        controller.LinkStatisticsChanged += (_, args) =>
        {
            events.Add(args);
            routes.Add(args.Node.LinkStatistics!.Value.Route);
        };
        simulator.Time.Advance(TimeSpan.FromMinutes(5));
        simulator.PriorityRoutes[2] = [2, 0x01, 3, 0x00, 0x00, 0x00, 0x03];

        // Act
        await node.ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetPriorityRoute, 2)));
        Assert.Equal(2, DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetRoutingInfo, 2)));
        var statistics = node.LinkStatistics!.Value;
        Assert.Equal<byte>([3], statistics.Route!.Repeaters);
        Assert.Equal(simulator.Time.GetUtcNow(), statistics.LastReadTime);
        // The event of the reads was raised before the read completed.
        Assert.Equal<byte>([3], routes[^1]!.Repeaters);
        Assert.All(events, args => Assert.Same(node, args.Node));
    }

    [Fact]
    public async Task WhenGetPriorityRouteIsNotListed_ThenOnlyTheNeighborsAreRead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));
        simulator.Unlist(FunctionId.GetPriorityRoute);

        // Act
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[2].LinkStatistics is { Neighbors: not null });
        await controller.Nodes[2].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.DoesNotContain(DiagnosticFrames(simulator), frame => frame.Function == FunctionId.GetPriorityRoute);
        Assert.Equal(2, DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetRoutingInfo, 2)));
        var statistics = controller.Nodes[2].LinkStatistics!.Value;
        Assert.Null(statistics.Route);
        Assert.Equal(simulator.Time.GetUtcNow(), statistics.LastReadTime);
        Assert.Equal<byte>([1], statistics.Neighbors!.Value);
    }

    [Fact]
    public async Task WhenNeitherFunctionIsListed_ThenReadLinkDiagnosticsCompletesWithoutSendingAnything()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));
        simulator.Unlist(FunctionId.GetPriorityRoute, FunctionId.GetRoutingInfo);
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[2].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(DiagnosticFrames(simulator));
        Assert.Equal(default(ZWaveLinkStatistics), controller.Nodes[2].LinkStatistics);
    }

    [Theory]
    [InlineData(new byte[] { 2, 0x07, 0x00, 0x00, 0x00, 0x00, 0x03 })]
    [InlineData(new byte[] { 5, 0x01, 0x00, 0x00, 0x00, 0x00, 0x03 })]
    [InlineData(new byte[] { 0xFF })]
    public async Task WhenGetPriorityRouteAnswersSomethingInvalid_ThenItIsNotSentAgainAndLoggedOnce(byte[] answer)
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(5));
        simulator.PriorityRoutes[2] = answer;

        // Act
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[5].LinkStatistics is { Neighbors: not null });
        await controller.Nodes[5].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal([(FunctionId.GetPriorityRoute, (byte)2)], DiagnosticFrames(simulator).Where(frame => frame.Function == FunctionId.GetPriorityRoute));
        Assert.Equal(3, DiagnosticFrames(simulator).Count(frame => frame.Function == FunctionId.GetRoutingInfo));
        Assert.Null(controller.Nodes[2].LinkStatistics!.Value.Route);
        Assert.Single(DiagnosticLogs(logger, FunctionId.GetPriorityRoute));
    }

    [Fact]
    public async Task WhenGetPriorityRouteAnswersGarbage_ThenItIsDisabled()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(5)) { PriorityRouteAnswer = SimulatedAnswer.Garbage };

        // Act
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[5].LinkStatistics is { Neighbors: not null });

        // Assert
        Assert.Single(DiagnosticFrames(simulator), frame => frame.Function == FunctionId.GetPriorityRoute);
    }

    [Fact]
    public async Task WhenGetPriorityRouteIsRefused_ThenItIsDisabledAndLoggedOnceAndTheNeighborsAreStillRead()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(5)) { PriorityRouteAnswer = SimulatedAnswer.Refused };

        // Act
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        await simulator.PassRetransmissionsAsync();
        await WaitForConnectReadsAsync(controller);
        await controller.Nodes[5].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var routeFrames = DiagnosticFrames(simulator).Where(frame => frame.Function == FunctionId.GetPriorityRoute).ToArray();
        Assert.Equal(new ZWaveControllerOptions().MaximumSendAttempts, routeFrames.Length);
        Assert.All(routeFrames, frame => Assert.Equal(2, frame.NodeId));
        Assert.Equal(3, DiagnosticFrames(simulator).Count(frame => frame.Function == FunctionId.GetRoutingInfo));
        Assert.Null(controller.Nodes[2].LinkStatistics!.Value.Route);
        Assert.Single(DiagnosticLogs(logger, FunctionId.GetPriorityRoute));
    }

    [Fact]
    public async Task WhenGetRoutingInfoIsRefused_ThenItIsDisabledAndLoggedOnceAndTheRoutesAreStillRead()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(5)) { RoutingInfoAnswer = SimulatedAnswer.Refused };
        simulator.PriorityRoutes[5] = [5, 0x01, 2, 0x00, 0x00, 0x00, 0x03];

        // Act
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        await simulator.PassRetransmissionsAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[5].LinkStatistics is { Route: not null });
        await controller.Nodes[5].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var neighborFrames = DiagnosticFrames(simulator).Where(frame => frame.Function == FunctionId.GetRoutingInfo).ToArray();
        Assert.Equal(new ZWaveControllerOptions().MaximumSendAttempts, neighborFrames.Length);
        Assert.All(neighborFrames, frame => Assert.Equal(2, frame.NodeId));
        Assert.Equal(3, DiagnosticFrames(simulator).Count(frame => frame.Function == FunctionId.GetPriorityRoute));
        Assert.Equal<byte>([2], controller.Nodes[5].LinkStatistics!.Value.Route!.Repeaters);
        Assert.Null(controller.Nodes[2].LinkStatistics!.Value.Neighbors);
        Assert.Single(DiagnosticLogs(logger, FunctionId.GetRoutingInfo));
    }

    [Fact]
    public async Task WhenGetRoutingInfoIsNotAnswered_ThenItIsDisabledAfterOneSecondAndASendDataIsWrittenBeforeADiagnosticRequestQueuedEarlier()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(5)) { RoutingInfoAnswer = SimulatedAnswer.Silent };
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            DiagnosticFrames(simulator).Contains((FunctionId.GetPriorityRoute, (byte)2)) && DiagnosticFrames(simulator).Contains((FunctionId.GetRoutingInfo, (byte)2)) &&
            simulator.Time.CountActiveTimers(SerialApiDriver.DiagnosticResponseTimeout) == 1);
        var driver = controller.Network.Driver;

        // Act
        // Both wait behind the unanswered request, the diagnostic one queued first.
        var diagnostic = driver.SendDiagnosticRequestAsync(FunctionId.GetPriorityRoute, LinkDiagnosticsFrames.GetPriorityRouteRequest(2), CancellationToken.None);
        var send = driver.SendDataAsync(5, SwitchBinarySetOn, CommandEncoding.DefaultTransmitOptions, CancellationToken.None);
        simulator.Time.Advance(SerialApiDriver.DiagnosticResponseTimeout);
        await Task.WhenAll(diagnostic, send).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[5].LinkStatistics is { LastReadTime: not null });

        // Assert
        var frames = simulator.Stick.ReceivedDataFrames.ToList();
        var sendIndex = frames.FindIndex(frame => frame.Function == FunctionId.SendData && frame.Payload[0] == 5 && frame.Payload.AsSpan(2).StartsWith(SwitchBinarySetOn));
        var diagnosticIndex = frames.FindLastIndex(frame => frame.Function == FunctionId.GetPriorityRoute && frame.Payload[0] == 2);
        Assert.InRange(sendIndex, 0, diagnosticIndex - 1);
        Assert.Equal(2, DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetPriorityRoute, 2)));
        Assert.Equal([(FunctionId.GetRoutingInfo, (byte)2)], DiagnosticFrames(simulator).Where(frame => frame.Function == FunctionId.GetRoutingInfo));
        Assert.Null(controller.Nodes[2].LinkStatistics!.Value.Neighbors);
        Assert.NotNull(controller.Nodes[2].LinkStatistics!.Value.Route);
        Assert.Single(DiagnosticLogs(logger, FunctionId.GetRoutingInfo));
    }

    [Fact]
    public async Task WhenANodeIsAsleep_ThenItsRouteIsReadWithoutSendingItAnything()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));

        // Act
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        await controller.Nodes[21].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetPriorityRoute, 21)));
        Assert.NotNull(controller.Nodes[21].LinkStatistics!.Value.Route);
        Assert.Equal(ZWaveNodeStatus.Asleep, controller.Nodes[21].Status);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SendData);
    }

    [Fact]
    public async Task WhenACommandNeedsARetry_ThenTheRouteOfTheNodeIsReadOnceAfterIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(30));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        simulator.Nodes[20].MissedAcknowledgements = 1;

        // Act
        await controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);
        // Reads are made in the order of their requests, so node 30's read ends after one requested before it.
        await controller.Nodes[30].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var frames = Frames(simulator);
        Assert.Equal(2, frames.Count(frame => frame == (FunctionId.GetPriorityRoute, 20)));
        Assert.Equal(1, frames.Count(frame => frame == (FunctionId.GetRoutingInfo, 20)));
        Assert.True(frames.LastIndexOf((FunctionId.SendData, 20)) < frames.LastIndexOf((FunctionId.GetPriorityRoute, 20)));
    }

    [Fact]
    public async Task WhenACommandFails_ThenTheRouteOfTheNodeIsReadOnceAfterIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9), SimulatedNodes.BinarySwitch(30));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[9].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default));
        await controller.Nodes[30].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<ZWaveTransmitException>(exception);
        var frames = Frames(simulator);
        Assert.Equal(2, frames.Count(frame => frame == (FunctionId.GetPriorityRoute, 9)));
        Assert.True(frames.LastIndexOf((FunctionId.SendData, 9)) < frames.LastIndexOf((FunctionId.GetPriorityRoute, 9)));
    }

    [Fact]
    public async Task WhenAPingIsNotAcknowledged_ThenTheRouteOfTheNodeIsReadOnceAfterIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9), SimulatedNodes.BinarySwitch(30));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        var framesBefore = simulator.Stick.ReceivedDataFrames.Count;

        // Act
        var isAlive = await controller.Nodes[9].PingAsync().WaitAsync(TestTimeouts.Default);
        // Reads are made in the order of their requests, so node 30's read ends after one requested before it.
        await controller.Nodes[30].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isAlive);
        var frames = Frames(simulator).Skip(framesBefore).ToList();
        Assert.Equal([(FunctionId.SendData, (byte)9), (FunctionId.GetPriorityRoute, (byte)9)], frames.Where(frame => frame.NodeId == 9));
    }

    [Fact]
    public async Task WhenTheCallerCancelsReadLinkDiagnostics_ThenTheWaitStopsAndTheReadsStillComplete()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(5));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        var node = controller.Nodes[2];
        simulator.PriorityRouteAnswer = SimulatedAnswer.Silent;
        simulator.Neighbors[2] = [5];
        using var cancellation = new CancellationTokenSource();
        var read = node.ReadLinkDiagnosticsAsync(cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetPriorityRoute, 2)) == 2 &&
            simulator.Time.CountActiveTimers(SerialApiDriver.DiagnosticResponseTimeout) == 1);

        // Act
        await cancellation.CancelAsync();
        var exception = await Record.ExceptionAsync(() => read.WaitAsync(TestTimeouts.Default));
        var neighborsWhenCanceled = node.LinkStatistics!.Value.Neighbors;
        simulator.Time.Advance(SerialApiDriver.DiagnosticResponseTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => node.LinkStatistics is { Neighbors: [5] }, () => string.Join(", ", node.LinkStatistics.Value.Neighbors ?? []));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal<byte>([1, 5], neighborsWhenCanceled!.Value);
        Assert.Equal(2, DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetRoutingInfo, 2)));
    }

    [Fact]
    public async Task WhenTwoRetriedCommandsFollowEachOther_ThenOnlyTheRouteOfTheirNodeIsReadAfterThem()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(30));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        // The first attempt of each command is not acknowledged.
        var sendData = 0;
        var handleRequest = simulator.Stick.RequestHandler!;
        simulator.Stick.RequestHandler = request =>
        {
            if (request.Function == FunctionId.SendData && request.Payload[0] == 20 && sendData++ % 2 == 0)
            {
                simulator.Nodes[20].MissedAcknowledgements = 1;
            }

            return handleRequest(request);
        };
        var endpoint = controller.Nodes[20].Endpoints[0];

        // Act
        var first = endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On });
        var second = endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.Off });
        await Task.WhenAll(first, second).WaitAsync(TestTimeouts.Default);
        await controller.Nodes[30].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        // Each command requests a read before it completes; a read that waits when the second one requests merges both.
        Assert.Equal(4, sendData);
        var frames = Frames(simulator);
        Assert.InRange(frames.Count(frame => frame == (FunctionId.GetPriorityRoute, 20)), 2, 3);
        Assert.True(frames.LastIndexOf((FunctionId.SendData, 20)) < frames.LastIndexOf((FunctionId.GetPriorityRoute, 20)));
        Assert.Equal(2, frames.Count(frame => frame == (FunctionId.GetPriorityRoute, 30)));
    }

    [Fact]
    public async Task WhenTheControllerHasTransmitReports_ThenARetryReadsNoRouteAndTheRouteComesFromTheReport()
    {
        // Arrange
        var report = new byte[TransmitReport.MinimumLength];
        report[2] = 1;
        report[3] = unchecked((byte)-60);
        report[11] = 30;
        report[15] = 0x03;
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(30)) { TransmitReport = report };
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        simulator.Nodes[20].MissedAcknowledgements = 1;

        // Act
        await controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);
        await controller.Nodes[30].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(controller.Network.Info.HasTransmitReports);
        Assert.Equal(1, DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetPriorityRoute, 20)));
        Assert.Equal(new ZWaveRoute([30], ZWaveRouteSpeed.Speed100K), controller.Nodes[20].LinkStatistics!.Value.Route);
    }

    [Fact]
    public async Task WhenNetworkManagementIsNotStoppedOnConnect_ThenTransmitReportsAreNotEnabledAndTheRouteIsStillRead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));

        // Act
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ReadLinkDiagnostics = true }).WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SerialApiSetup);
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Contains((FunctionId.GetPriorityRoute, (byte)2), DiagnosticFrames(simulator));
        Assert.NotNull(controller.Nodes[2].LinkStatistics!.Value.Route);
    }

    [Fact]
    public async Task WhenTheControllerIsDisposedDuringARead_ThenTheDisposalDoesNotWaitForTheResponseTimeout()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2)) { PriorityRouteAnswer = SimulatedAnswer.Silent };
        var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => DiagnosticFrames(simulator).Contains((FunctionId.GetPriorityRoute, (byte)2)));
        var read = controller.Nodes[2].ReadLinkDiagnosticsAsync();

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        var exception = await Record.ExceptionAsync(() => read.WaitAsync(TestTimeouts.Default));
        Assert.IsType<ObjectDisposedException>(exception);
        Assert.Single(DiagnosticFrames(simulator));
    }

    [Fact]
    public async Task WhenTheControllerIsDisposedDuringTheCallersOwnRead_ThenTheReadFaultsWithObjectDisposedException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));
        var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        simulator.PriorityRouteAnswer = SimulatedAnswer.Silent;
        var read = controller.Nodes[2].ReadLinkDiagnosticsAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetPriorityRoute, 2)) == 2);

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        var exception = await Record.ExceptionAsync(() => read.WaitAsync(TestTimeouts.Default));
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public async Task WhenTheConnectionFailsDuringTheCallersOwnRead_ThenTheReadFaultsWithZWaveConnectionException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        simulator.PriorityRouteAnswer = SimulatedAnswer.Silent;
        var read = controller.Nodes[2].ReadLinkDiagnosticsAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => DiagnosticFrames(simulator).Count(frame => frame == (FunctionId.GetPriorityRoute, 2)) == 2);

        // Act
        simulator.Stick.Disconnect();

        // Assert
        var exception = await Record.ExceptionAsync(() => read.WaitAsync(TestTimeouts.Default));
        Assert.IsType<ZWaveConnectionException>(exception);
    }

    [Fact]
    public async Task WhenTheReadsStopAfterAnUnexpectedError_ThenLaterReadsThrowInvalidOperationExceptionWhileTheConnectionIsUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        // The read time of the route read throws, which ends the reads of this connection.
        simulator.Time.FailNextUtcNow(new InvalidOperationException("The clock failed."));

        // Act
        var failedRead = await Record.ExceptionAsync(() => controller.Nodes[2].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default));
        var laterRead = await Record.ExceptionAsync(() => controller.Nodes[2].ReadLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Contains("unexpected error", Assert.IsType<InvalidOperationException>(failedRead).Message, StringComparison.Ordinal);
        Assert.Contains("unexpected error", Assert.IsType<InvalidOperationException>(laterRead).Message, StringComparison.Ordinal);
        Assert.False(controller.Network.Stopping.IsCancellationRequested);
        Assert.True(await controller.Nodes[2].PingAsync().WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenANodeIsAdded_ThenItsRouteAndNeighborsAreRead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);
        await WaitForConnectReadsAsync(controller);
        var operation = await controller.StartAddNodeAsync(TimeSpan.FromSeconds(59), onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(24);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        simulator.AddNetworkNode(24);

        // Act
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes.TryGetValue(24, out var node) && node.LinkStatistics is { LastReadTime: not null, Neighbors: not null });

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Added, result.Outcome);
        Assert.Equal([(FunctionId.GetPriorityRoute, (byte)24), (FunctionId.GetRoutingInfo, (byte)24)], DiagnosticFrames(simulator).Where(frame => frame.NodeId == 24));
        Assert.Equal<byte>([1, 20], controller.Nodes[24].LinkStatistics!.Value.Neighbors!.Value);
    }

    [Fact]
    public async Task WhenTheOptionIsOff_ThenNothingIsReadAndReadLinkDiagnosticsThrows()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.MissedAcknowledgements = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);
        var exception = Record.Exception(() => { _ = controller.Nodes[20].ReadLinkDiagnosticsAsync(); });

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Empty(DiagnosticFrames(simulator));
    }

    [Fact]
    public async Task WhenReadLinkDiagnosticsIsCalledForTheControllersOwnNode_ThenItThrows()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var exception = Record.Exception(() => { _ = controller.Nodes[SimulatedController.OwnNodeId].ReadLinkDiagnosticsAsync(); });

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
    }

    private static Task WaitForConnectReadsAsync(ZWaveController controller) =>
        AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes.Values
            .Where(node => node.Id != controller.OwnNodeId)
            .All(node => node.LinkStatistics is { LastReadTime: not null, Neighbors: not null }));

    // The function and the first payload byte, the node ID of SendData and of the diagnostic requests, of every request.
    private static List<(byte Function, byte NodeId)> Frames(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Select(frame => (frame.Function, frame.Payload.Length > 0 ? frame.Payload[0] : (byte)0)).ToList();

    private static (byte Function, byte NodeId)[] DiagnosticFrames(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames
            .Where(frame => frame.Function is FunctionId.GetPriorityRoute or FunctionId.GetRoutingInfo)
            .Select(frame => (frame.Function, frame.Payload[0]))
            .ToArray();

    private static byte[][] DiagnosticPayloads(SimulatedController simulator, byte function) =>
        simulator.Stick.ReceivedDataFrames.Where(frame => frame.Function == function).Select(frame => frame.Payload.ToArray()).ToArray();

    private static (LogLevel Level, string Message, Exception? Exception)[] DiagnosticLogs(RecordingLogger logger, byte function) =>
        logger.Entries.Where(entry => entry.Level == LogLevel.Information && entry.Message.Contains($"0x{function:X2}", StringComparison.Ordinal)).ToArray();
}
