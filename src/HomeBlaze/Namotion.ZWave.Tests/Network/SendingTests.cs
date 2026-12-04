using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class SendingTests
{
    private static readonly TimeSpan NotAcceptedDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan JammedDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task WhenACommandIsSentToAListeningNode_ThenTheNodeReceivesItAndBecomesAlive()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var changes = new List<(ZWaveNodeStatus Previous, ZWaveNodeStatus Status)>();
        controller.NodeStatusChanged += (_, args) => changes.Add((args.PreviousStatus, args.Status));

        // Act
        await controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        var received = Assert.Single(simulator.Nodes[20].Received);
        Assert.Equal(SwitchBinaryTargetValue.On, Assert.IsType<SwitchBinarySet>(received.Command).TargetValue);
        Assert.Equal(ZWaveNodeStatus.Alive, controller.Nodes[20].Status);
        Assert.Equal(new[] { (ZWaveNodeStatus.Unknown, ZWaveNodeStatus.Alive) }, changes);
    }

    [Fact]
    public async Task WhenSeveralCommandsAreQueuedForANode_ThenTheNodeReceivesThemInTheirOrder()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];

        // Act
        var sends = new[]
        {
            endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }),
            endpoint.SendAsync(new SwitchBinaryGet()),
            endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.Off })
        };
        await Task.WhenAll(sends).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(
            new IZWaveCommand[]
            {
                new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On },
                new SwitchBinaryGet(),
                new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.Off }
            },
            simulator.Nodes[20].Received.Select(item => item.Command));
    }

    [Fact]
    public async Task WhenAListeningNodeAcknowledgesNoAttempt_ThenThreeAttemptsAreMadeAndItIsDead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[9].Endpoints[0].SendAsync(new SwitchBinaryGet(), CancellationToken.None).WaitAsync(TestTimeouts.Default));

        // Assert
        var transmit = Assert.IsType<ZWaveTransmitException>(exception);
        Assert.Equal(ZWaveTransmitStatus.NoAck, transmit.TransmitStatus);
        Assert.Equal(3, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == 0x13));
        Assert.Equal(ZWaveNodeStatus.Dead, controller.Nodes[9].Status);
    }

    [Fact]
    public async Task WhenAListeningNodeBecomesDead_ThenTheRequestsQueuedBeforeFailWithoutBeingSentAndALaterRequestIsSent()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[9].Endpoints[0];

        // The first attempt waits until all commands are queued, so that the node can't be dead before.
        var allQueued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        simulator.Stick.AcknowledgementHandler = _ =>
        {
            allQueued.Task.Wait(TestTimeouts.Default);
            return null;
        };

        // Act
        var queued = Enumerable.Range(0, 3).Select(_ => endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On })).ToArray();
        allQueued.SetResult();
        var exceptions = new List<Exception?>();
        foreach (var send in queued)
        {
            exceptions.Add(await Record.ExceptionAsync(() => send.WaitAsync(TestTimeouts.Default)));
        }

        var framesBeforeLaterRequest = CountSendData(simulator);
        var later = await Record.ExceptionAsync(() => endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.Off }).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.All(exceptions, exception => Assert.Equal(ZWaveTransmitStatus.NoAck, Assert.IsType<ZWaveTransmitException>(exception).TransmitStatus));
        Assert.Equal("Node 9 is presumed dead: it acknowledged no attempt of an earlier command or ping, so this command was not sent.", exceptions[1]!.Message);
        Assert.Equal(exceptions[1]!.Message, exceptions[2]!.Message);
        Assert.Equal(3, framesBeforeLaterRequest);
        Assert.Equal(ZWaveTransmitStatus.NoAck, Assert.IsType<ZWaveTransmitException>(later).TransmitStatus);
        Assert.Equal(6, CountSendData(simulator));
        Assert.Equal(ZWaveNodeStatus.Dead, controller.Nodes[9].Status);
    }

    [Fact]
    public async Task WhenAPingToAListeningNodeIsNotAcknowledged_ThenTheRequestsQueuedBeforeFailWithoutBeingSent()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        // The Get holds the queue while it waits for its report, so the commands behind it stay queued during the ping.
        var get = endpoint.GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(ReportTimeout);
        var queued = Enumerable.Range(0, 2).Select(_ => endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On })).ToArray();
        node.IsDead = true;

        // Act
        var alive = await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default);
        simulator.Time.Advance(ReportTimeout);
        await Record.ExceptionAsync(() => get.WaitAsync(TestTimeouts.Default));
        var exceptions = new List<Exception?>();
        foreach (var send in queued)
        {
            exceptions.Add(await Record.ExceptionAsync(() => send.WaitAsync(TestTimeouts.Default)));
        }

        // Assert
        Assert.False(alive);
        Assert.Equal(ZWaveNodeStatus.Dead, controller.Nodes[20].Status);
        Assert.All(exceptions, exception => Assert.Equal(
            "Node 20 is presumed dead: it acknowledged no attempt of an earlier command or ping, so this command was not sent.",
            Assert.IsType<ZWaveTransmitException>(exception).Message));
        Assert.Equal(2, CountSendData(simulator));
    }

    [Fact]
    public async Task WhenAStatusHandlerQueuesARequestAsTheNodeBecomesDead_ThenTheRequestIsSent()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[9].Endpoints[0];
        var queuedOnDeath = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.NodeStatusChanged += (_, args) =>
        {
            if (args.Status == ZWaveNodeStatus.Dead)
            {
                queuedOnDeath.TrySetResult(endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.Off }));
            }
        };

        // Act
        var first = await Record.ExceptionAsync(() => endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default));
        var send = await queuedOnDeath.Task.WaitAsync(TestTimeouts.Default);
        var later = await Record.ExceptionAsync(() => send.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType<ZWaveTransmitException>(first);
        Assert.DoesNotContain("presumed dead", Assert.IsType<ZWaveTransmitException>(later).Message);
        Assert.Equal(6, CountSendData(simulator));
    }

    [Fact]
    public async Task WhenSendDataAttemptsIsOne_ThenANodeThatDoesNotAcknowledgeGetsOneAttempt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { SendDataAttempts = 1 }).WaitAsync(TestTimeouts.Default);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[9].Endpoints[0].SendAsync(new SwitchBinaryGet()).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType<ZWaveTransmitException>(exception);
        Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == 0x13);
    }

    [Fact]
    public async Task WhenTheFirstAttemptIsNotAcknowledged_ThenTheSecondSucceedsAndTheNodeIsAlive()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.MissedAcknowledgements = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet(), CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == 0x13));
        Assert.Equal(ZWaveNodeStatus.Alive, controller.Nodes[20].Status);
    }

    [Fact]
    public async Task WhenTheControllerDoesNotAcceptSendData_ThenItIsRetriedAfter500Milliseconds()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedSendData = 1 };
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var send = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet(), CancellationToken.None);
        await simulator.Time.WaitForTimerAsync(NotAcceptedDelay);
        simulator.Time.Advance(NotAcceptedDelay);
        await send.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Single(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenTheControllerAcceptsNoneOfThreeAttempts_ThenTheRequestFailsWithAControllerException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedSendData = 3 };
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var send = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(NotAcceptedDelay);
        simulator.Time.Advance(NotAcceptedDelay);
        await simulator.Time.WaitForTimerAsync(NotAcceptedDelay, occurrence: 2);
        simulator.Time.Advance(NotAcceptedDelay);

        // Assert
        await Assert.ThrowsAsync<ZWaveControllerException>(() => send.WaitAsync(TestTimeouts.Default));
        Assert.Equal(3, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == 0x13));
        Assert.Empty(simulator.Nodes[20].Received);
        Assert.Equal(ZWaveNodeStatus.Unknown, controller.Nodes[20].Status);
    }

    [Fact]
    public async Task WhenTheTransmissionFailsAsJammed_ThenItIsRetriedAfterOneSecond()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.JammedTransmissions = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var send = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(JammedDelay);
        var framesDuringDelay = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == 0x13);
        simulator.Time.Advance(JammedDelay);
        await send.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(1, framesDuringDelay);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == 0x13));
        Assert.Single(simulator.Nodes[20].Received);
        Assert.Equal(ZWaveNodeStatus.Alive, controller.Nodes[20].Status);
    }

    [Fact]
    public async Task WhenEveryAttemptFailsAsJammed_ThenTheRequestFailsWithTheStatusAndTheNodeIsNotDead()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.JammedTransmissions = 3;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var send = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(JammedDelay);
        simulator.Time.Advance(JammedDelay);
        await simulator.Time.WaitForTimerAsync(JammedDelay, occurrence: 2);
        simulator.Time.Advance(JammedDelay);

        // Assert
        var exception = await Assert.ThrowsAsync<ZWaveTransmitException>(() => send.WaitAsync(TestTimeouts.Default));
        Assert.Equal(ZWaveTransmitStatus.Fail, exception.TransmitStatus);
        Assert.Equal(3, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == 0x13));
        Assert.Equal(ZWaveNodeStatus.Unknown, controller.Nodes[20].Status);
    }

    [Fact]
    public async Task WhenTheNodeSentAFrameDuringTheLastAttempt_ThenItsNoAckDoesNotMakeItDead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var network = controller.Network;
        var node = controller.Nodes[20];
        var before = node.State;
        await network.InvokeAsync(() => node.State = node.State with { ActivitySequence = before.ActivitySequence + 1 }).WaitAsync(TestTimeouts.Default);

        // Act
        await network.InvokeAsync(() => network.OnNotAcknowledged(node, before)).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNodeStatus.Unknown, node.Status);
    }

    [Fact]
    public async Task WhenAListeningNodeSendsAReportBeforeTheNoAckOfItsLastAttempt_ThenItIsNeverDead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var handler = simulator.Stick.RequestHandler!;
        // The node's report reaches the host before the transmit report, which says that the node acknowledged no attempt.
        simulator.Stick.RequestHandler = request => request.Function == FunctionId.SendData && request.Payload[2] == (byte)ZWaveCommandClassId.SwitchBinary
            ?
            [
                FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01]),
                FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 20, 0x03, (byte)ZWaveCommandClassId.SwitchBinary, SwitchBinaryReport.CommandId, 0xFF]),
                FrameEncoder.Encode(FrameType.Request, FunctionId.SendData, [request.Payload[^1], (byte)ZWaveTransmitStatus.NoAck, 0x00, 0x02])
            ]
            : handler(request);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { SendDataAttempts = 1 }).WaitAsync(TestTimeouts.Default);
        var statuses = new List<ZWaveNodeStatus>();
        controller.NodeStatusChanged += (_, args) => statuses.Add(args.Status);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[20].Endpoints[0]
            .SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }, CancellationToken.None)
            .WaitAsync(TestTimeouts.Default));
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.NoAck, Assert.IsType<ZWaveTransmitException>(exception).TransmitStatus);
        Assert.Equal(new[] { ZWaveNodeStatus.Alive }, statuses);
    }

    [Fact]
    public async Task WhenANodeThatCanSleepAcknowledges_ThenItIsAwake()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        node.IsAwake = true;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var alive = await controller.Nodes[21].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(alive);
        Assert.Equal(ZWaveNodeStatus.Awake, controller.Nodes[21].Status);
    }

    [Fact]
    public async Task WhenADeadNodeIsPinged_ThenOneNoOperationIsSentAndThePingReturnsFalse()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var alive = await controller.Nodes[9].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(alive);
        var frame = Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == 0x13);
        Assert.Equal(new byte[] { 9, 1, 0x00, 0x01 }, frame.Payload[..^1]);
        Assert.Equal(ZWaveNodeStatus.Dead, controller.Nodes[9].Status);
    }

    [Fact]
    public async Task WhenADeadNodeAnswersAPing_ThenItIsAliveAgain()
    {
        // Arrange
        var node = SimulatedNodes.Dead(9);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await controller.Nodes[9].PingAsync().WaitAsync(TestTimeouts.Default);
        node.IsDead = false;

        // Act
        var alive = await controller.Nodes[9].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(alive);
        Assert.Equal(ZWaveNodeStatus.Alive, controller.Nodes[9].Status);
    }

    [Fact]
    public async Task WhenARequestIsCanceledWhileQueuedBehindAnother_ThenItIsNeverWritten()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        simulator.Stick.AcknowledgesFrames = false;
        var endpoint = controller.Nodes[20].Endpoints[0];
        var framesBefore = simulator.Stick.ReceivedDataFrames.Count;
        var first = endpoint.SendAsync(new SwitchBinaryGet(), CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var second = endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }, cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Stick.ReceivedDataFrames.Count == framesBefore + 1);

        // Act
        await cancellation.CancelAsync();
        simulator.Stick.AcknowledgesFrames = true;
        simulator.Stick.SendToHost(0x06);
        simulator.Stick.SendFrame(FrameType.Response, 0x13, 0x01);
        simulator.Stick.SendFrame(FrameType.Request, 0x13, 0x01, 0x00);
        await first.WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TestTimeouts.Default));
        Assert.Equal(framesBefore + 1, simulator.Stick.ReceivedDataFrames.Count);
    }

    [Fact]
    public async Task WhenAStatusChangedHandlerThrows_ThenTheNextHandlerStillRuns()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var secondRan = false;
        controller.NodeStatusChanged += (_, _) => throw new InvalidOperationException("Handler failure.");
        controller.NodeStatusChanged += (_, _) => secondRan = true;

        // Act
        await controller.Nodes[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(secondRan);
    }

    [Fact]
    public async Task WhenTheConnectionFails_ThenQueuedRequestsFaultWithTheConnectionException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        simulator.Stick.AcknowledgesFrames = false;
        var endpoint = controller.Nodes[20].Endpoints[0];
        var first = endpoint.SendAsync(new SwitchBinaryGet(), CancellationToken.None);
        var second = endpoint.SendAsync(new SwitchBinaryGet(), CancellationToken.None);

        // Act
        simulator.Stick.Disconnect();

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => first.WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => second.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheConnectionFails_ThenEveryQueuedRequestFailsWithItsOwnExceptionAroundTheConnectionFailure()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];
        var sends = Enumerable.Range(0, 20).Select(value => endpoint.SendAsync(new BasicSet { Value = (byte)value })).ToArray();

        // Act
        simulator.Stick.Disconnect();
        var failure = await Record.ExceptionAsync(() => controller.Completion.WaitAsync(TestTimeouts.Default));
        var exceptions = new List<Exception?>();
        foreach (var send in sends)
        {
            exceptions.Add(await Record.ExceptionAsync(() => send.WaitAsync(TestTimeouts.Default)));
        }

        // Assert
        Assert.All(exceptions, exception => Assert.Same(failure, Assert.IsType<ZWaveConnectionException>(exception).InnerException));
        Assert.Equal(exceptions.Count, exceptions.Distinct(ReferenceEqualityComparer.Instance).Count());
    }

    [Fact]
    public async Task WhenTheConnectionFailed_ThenALaterRequestFaultsWithTheConnectionException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Network.Stopping.IsCancellationRequested);

        // Act
        var send = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet());
        var ping = controller.Nodes[20].PingAsync();

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => send.WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => ping.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenDisposedDuringARetryDelay_ThenTheRequestFailsWithObjectDisposedAndDisposalCompletes()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedSendData = 1 };
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var send = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(NotAcceptedDelay);
        var queued = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet());

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => send.WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => queued.WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinaryGet()).WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheCommandIsNull_ThenSendThrowsArgumentNull()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => { _ = controller.Nodes[20].Endpoints[0].SendAsync(null!); });
    }

    private static int CountSendData(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData);
}
