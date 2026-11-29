using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests;

[CollectionDefinition(nameof(UnobservedTaskExceptionTests), DisableParallelization = true)]
public class UnobservedTaskExceptionCollection;

// Runs alone and collects the garbage of earlier tests before it listens, so only its own tasks can be reported.
[Collection(nameof(UnobservedTaskExceptionTests))]
public class UnobservedTaskExceptionTests
{
    private static readonly TimeSpan AcknowledgementTimeout = TimeSpan.FromMilliseconds(1600);

    [Fact]
    public async Task WhenConnectFailsBecauseAWriteTimesOut_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(ConnectWithHungWriteAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task WhenConnectFailsBecauseTheControllerStoppedResponding_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(ConnectToUnresponsiveControllerAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task WhenTheConnectionFailsWhileSendDataWaitsForItsCallback_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(FailWhileWaitingForTheCallbackAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task WhenSendDataIsCanceledAndTheDriverDisposedWhileWaitingForTheCallback_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(CancelAndDisposeWhileWaitingForTheCallbackAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task WhenTheConnectionOfAControllerWithNodesFailsAndItIsDisposed_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(FailAndDisposeControllerWithNodesAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    [Fact]
    public async Task WhenAGetsPredicateThrowsOnAReportThatPrecedesTheNodesNoAck_ThenNoTaskExceptionIsUnobserved()
    {
        // Act
        var unobserved = await CollectUnobservedExceptionsAsync(ThrowInPredicateBeforeNoAckAsync);

        // Assert
        Assert.Empty(unobserved);
    }

    private static async Task<IReadOnlyCollection<Exception>> CollectUnobservedExceptionsAsync(Func<Task> scenario)
    {
        CollectGarbage();
        var unobserved = new ConcurrentQueue<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args) => unobserved.Enqueue(args.Exception);

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            await scenario();
            CollectGarbage();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }

        return unobserved;
    }

    // Not inlined, so that no task of the scenario stays reachable from the caller's frame during the collection.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task ConnectWithHungWriteAsync()
    {
        var time = new TimerRecordingTimeProvider();
        var stick = FakeZWaveStick.CreateWithController();
        stick.HangWrites = true;

        var connect = ZWaveController.ConnectAsync(stick, new ZWaveControllerOptions { TimeProvider = time });
        await time.WaitForTimerAsync(AcknowledgementTimeout);
        time.Advance(AcknowledgementTimeout);

        await Assert.ThrowsAsync<ZWaveConnectionException>(() => connect.WaitAsync(TestTimeouts.Default));
        Assert.True(stick.IsDisposed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task ConnectToUnresponsiveControllerAsync()
    {
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };

        var connect = ZWaveController.ConnectAsync(stick, new ZWaveControllerOptions { TimeProvider = time });
        await time.WaitForTimerAsync(AcknowledgementTimeout);
        time.Advance(AcknowledgementTimeout);
        await time.WaitForTimerAsync(TimeSpan.FromMilliseconds(100));
        time.Advance(TimeSpan.FromMilliseconds(100));
        await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 2);
        time.Advance(AcknowledgementTimeout);
        await time.WaitForTimerAsync(TimeSpan.FromMilliseconds(1100));
        time.Advance(TimeSpan.FromMilliseconds(1100));
        await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 3);
        time.Advance(AcknowledgementTimeout);

        await Assert.ThrowsAsync<ZWaveConnectionException>(() => connect.WaitAsync(TestTimeouts.Default));
        Assert.True(stick.IsDisposed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailWhileWaitingForTheCallbackAsync()
    {
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync(time);

        var send = driver.SendDataAsync(0x14, new byte[] { 0x25, 0x02 }, 0x25, CancellationToken.None);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(30));
        stick.Disconnect();

        await Assert.ThrowsAsync<ZWaveConnectionException>(() => send.WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => driver.Completion.WaitAsync(TestTimeouts.Default));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task CancelAndDisposeWhileWaitingForTheCallbackAsync()
    {
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        var driver = await stick.StartDriverAsync(time);
        using var cancellation = new CancellationTokenSource();

        var send = driver.SendDataAsync(0x14, new byte[] { 0x25, 0x02 }, 0x25, cancellation.Token);
        await time.WaitForTimerAsync(TimeSpan.FromSeconds(30));
        await cancellation.CancelAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        await driver.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send.WaitAsync(TestTimeouts.Default));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task FailAndDisposeControllerWithNodesAsync()
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        simulator.Stick.Disconnect();
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => controller.Completion.WaitAsync(TestTimeouts.Default));
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        await Assert.ThrowsAsync<ZWaveConnectionException>(() => controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task ThrowInPredicateBeforeNoAckAsync()
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        simulator.Stick.RequestHandler = ReportBeforeNoAck(simulator.Stick.RequestHandler!);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { SendDataAttempts = 1 }).WaitAsync(TestTimeouts.Default);

        var get = controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet(), _ => throw new InvalidOperationException("The predicate failed."));

        Assert.NotNull(await Record.ExceptionAsync(() => get.WaitAsync(TestTimeouts.Default)));
    }

    // Answers a Binary Switch Get with the report before the transmit report, which says the node did not acknowledge.
    private static Func<DataFrame, IReadOnlyList<byte[]>?> ReportBeforeNoAck(Func<DataFrame, IReadOnlyList<byte[]>?> handler) => request =>
    {
        if (request.Function != FunctionId.SendData || request.Payload[2] != (byte)ZWaveCommandClassId.SwitchBinary)
        {
            return handler(request);
        }

        var report = new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }.Encode(1);
        return
        [
            FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01]),
            FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, request.Payload[0], (byte)report.Length, .. report]),
            FrameEncoder.Encode(FrameType.Request, FunctionId.SendData, [request.Payload[^1], (byte)ZWaveTransmitStatus.NoAck, 0x00, 0x02])
        ];
    };

    private static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
}
