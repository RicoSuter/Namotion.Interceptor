using System.Collections.Concurrent;
using HomeBlaze.Abstractions.Devices;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>
/// Start Pairing while pairing already runs: the hub stops it, waits until its result was handled and starts it again,
/// unless something else came first.
/// </summary>
public class ZWaveHubPairingRestartTests
{
    private const byte AddFunction = FunctionId.AddNodeToNetwork;

    private const string StoppedOrReplaced = "Pairing does not start again, as it was stopped or something else was started meanwhile.";
    private const string Disconnected = "Pairing does not start again, as the hub closed the connection meanwhile.";
    private const string Found = "Pairing does not start again, as a device was found. The stick finishes with this device.";
    private const string Unclear = "Pairing does not start again, as the result of the stopped one is unclear.";
    private const string TooSlow = "Pairing does not start again, as stopping it takes longer than 10 s. It is still being stopped.";

    private static readonly TimeSpan FirstDuration = TimeSpan.FromSeconds(50);
    private static readonly TimeSpan NewDuration = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData(30, 30)]
    [InlineData(600, 60)]
    [InlineData(null, 60)]
    public async Task WhenPairingStartsAgainWhileItWaits_ThenTheStickIsStoppedAndStartedWithTheNewDuration(int? seconds, int expectedSeconds)
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await WaitForReadyAsync(hub);
        IPairingController pairing = hub;

        // Act
        await pairing.StartPairingAsync(FirstDuration, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.Time.Advance(TimeSpan.FromSeconds(30));
        await pairing.StartPairingAsync(seconds is { } duration ? TimeSpan.FromSeconds(duration) : null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.CurrentOperation == ZWaveHubOperationKind.AddingDevice && hub.OperationDeadline == simulator.Time.GetUtcNow() + TimeSpan.FromSeconds(expectedSeconds));
        Assert.Equal(2, simulator.CountStarts(AddFunction));
        Assert.Equal(2, simulator.GetStops(AddFunction).Length);
        Assert.Equal(SimulatedControllerMode.Adding, simulator.Management.Mode);
        Assert.True(hub.StartPairing_IsEnabled);
        Assert.True(hub.StopPairing_IsEnabled);
        Assert.False(hub.StartRemovingDevice_IsEnabled);
        Assert.False(hub.StopRemovingDevice_IsEnabled);
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.IsRestartingPairing);
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("failed")]
    [InlineData("stopped")]
    public async Task WhenPairingIsStartedAgainBeforeTheStickIsReady_ThenItWaitsForThatStartAndThrowsItsFailure(string end)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);

        // Act
        var first = hub.StartPairingAsync(FirstDuration, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountStarts(AddFunction) == 1);
        var restart = hub.StartPairingAsync(NewDuration, CancellationToken.None);
        var stopsBefore = simulator.GetStops(AddFunction);
        var isRestartDoneBefore = restart.IsCompleted;
        simulator.Management.ReportsReady = true;
        switch (end)
        {
            case "ready":
                simulator.Management.SendProgress(SimulatedNetworkManagement.LearnReady);
                break;
            case "failed":
                simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
                break;
            default:
                await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
        }

        var firstException = await Record.ExceptionAsync(() => first.WaitAsync(TestTimeouts.Default));
        var exception = await Record.ExceptionAsync(() => restart.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Empty(stopsBefore);
        Assert.False(isRestartDoneBefore);
        Assert.Same(firstException, exception);
        Assert.Equal(end == "ready", exception is null);
        Assert.Equal(end == "ready" ? 2 : 1, simulator.CountStarts(AddFunction));
        await AsyncTestHelpers.WaitUntilAsync(() =>
            (hub.OperationDeadline == simulator.Time.GetUtcNow() + NewDuration) == (end == "ready") && hub.IsPairing == (end == "ready"));
    }

    [Theory]
    [InlineData("stopped", StoppedOrReplaced)]
    [InlineData("found", Found)]
    [InlineData("unclear", Unclear)]
    [InlineData("disconnected", Unclear)]
    [InlineData("hub stopped", Unclear)]
    [InlineData("too slow", TooSlow)]
    [InlineData("canceled", null)]
    public async Task WhenARestartWaitsForTheEndOfPairing_ThenItDoesNotStartAgainAfterAnythingButACleanStop(string end, string? expectedMessage)
    {
        // Arrange: no answer to the STOP. The interview is done, so that no other timer has the time of the limit.
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        var hub = CreateHub(simulator);
        using var cancellation = new CancellationTokenSource();
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(FirstDuration, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var timers = simulator.Time.Timers.Count(timer => timer.DueTime == ZWaveHubOperations.StopTimeout);
        var answerTimers = simulator.Time.Timers.Count(timer => timer.DueTime == NetworkOperationLimits.StopAnswer);
        var restart = hub.StartPairingAsync(NewDuration, cancellation.Token);

        // Until the ACK of the STOP was handled, so that its time doesn't pass.
        await simulator.Time.WaitForTimerAsync(NetworkOperationLimits.StopAnswer, answerTimers + 1);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { OperationStep: ZWaveNetworkOperationStep.Finishing, IsRestartingPairing: true });
        var isEnabled = hub.StartPairing_IsEnabled && hub.StopPairing_IsEnabled;

        // Act
        var stop = Task.CompletedTask;
        switch (end)
        {
            case "stopped":
                stop = hub.StopPairingAsync(CancellationToken.None);
                break;
            case "found":
                simulator.FinishAdd(24);
                await simulator.WaitForStopAsync(AddFunction, count: 2);
                break;
            case "unclear":
                simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
                break;
            case "disconnected":
                simulator.Stick.Disconnect();
                break;
            case "hub stopped":
                await hub.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
            case "too slow":
                await simulator.PassAsync(ZWaveHubOperations.StopTimeout, timers + 1);
                break;
            default:
                await cancellation.CancelAsync();
                break;
        }

        // Pairing is still being stopped when the wait for it ended first.
        var exceptionBeforeTheEnd = expectedMessage is TooSlow or null ? await Record.ExceptionAsync(() => restart.WaitAsync(TestTimeouts.Default)) : null;
        simulator.Management.SendCallback(AddFunction, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done, 24);
        var exception = exceptionBeforeTheEnd ?? await Record.ExceptionAsync(() => restart.WaitAsync(TestTimeouts.Default));
        await stop.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { CurrentOperation: ZWaveHubOperationKind.None, IsRestartingPairing: false });

        // Assert
        Assert.True(isEnabled);
        Assert.IsAssignableFrom(expectedMessage is null ? typeof(OperationCanceledException) : typeof(InvalidOperationException), exception);
        Assert.Equal(expectedMessage ?? exception.Message, exception.Message);
        Assert.Equal(end == "found", hub.Devices.ContainsKey(24));
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(1, simulator.CountStarts(AddFunction));
        Assert.False(hub.StopPairing_IsEnabled);
    }

    [Theory]
    [InlineData("nothing", null, 2)]
    [InlineData("stop", StoppedOrReplaced, 1)]
    [InlineData("stop on its own thread", StoppedOrReplaced, 1)]
    [InlineData("start pairing", StoppedOrReplaced, 2)]
    [InlineData("start removing", StoppedOrReplaced, 1)]
    [InlineData("start removing and end it", StoppedOrReplaced, 1)]
    [InlineData("stop removing", null, 2)]
    [InlineData("reconnect", Disconnected, 1)]
    [InlineData("setting", Disconnected, 1)]
    [InlineData("stop the hub", Disconnected, 1)]
    [InlineData("dispose the hub", Disconnected, 1)]
    [InlineData("cancel", null, 1)]
    public async Task WhenSomethingHappensBetweenTheTwoOperationsOfARestart_ThenOnlyTheLastCallDecides(string change, string? expectedMessage, int expectedStarts)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        var time = new ObservedTimeProvider(simulator.Time);
        var hub = CreateHub(simulator, time);
        using var cancellation = new CancellationTokenSource();
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(FirstDuration, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var held = new HeldRestart(hub, time, change == "stop on its own thread" ? () => _ = hub.StopPairingAsync(CancellationToken.None) : null, cancellation.Token);
        await held.IsHeld.WaitAsync(TestTimeouts.Default);
        await simulator.WaitForStopAsync(AddFunction);
        simulator.Management.StopAnswer = SimulatedNetworkManagement.Done;
        simulator.Management.SendCallback(AddFunction, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { CurrentOperation: ZWaveHubOperationKind.None, OperationBlockedReason: null });
        var isEnabled = hub.StartPairing_IsEnabled && hub.StopPairing_IsEnabled;

        // Act
        switch (change)
        {
            case "stop":
                await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
            case "start pairing":
                await hub.StartPairingAsync(FirstDuration, CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
            case "start removing":
                await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
            case "start removing and end it":
                await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                await hub.StopRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
            case "stop removing":
                await hub.StopRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
            case "reconnect":
                await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.Controller is not null);
                break;
            case "setting":
                hub.ConfigureLifeline = false;
                await hub.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.Controller is not null);
                break;
            case "stop the hub":
                await hub.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                break;
            case "dispose the hub":
                hub.Dispose();
                await AsyncTestHelpers.WaitUntilAsync(() => hub.Controller is null);
                break;
            case "cancel":
                await cancellation.CancelAsync();
                break;
        }

        held.Release();
        var exception = await Record.ExceptionAsync(() => held.Call.WaitAsync(TestTimeouts.Default));

        // Assert: the mode is the one of the last call, also once the hub handled everything before.
        Assert.True(isEnabled);
        Assert.Equal(change == "cancel", exception is OperationCanceledException);
        Assert.Equal(expectedMessage ?? exception?.Message, exception?.Message);
        Assert.Equal(expectedMessage is not null || change == "cancel", exception is not null);
        Assert.Equal(expectedStarts, simulator.CountStarts(AddFunction));
        var expectedMode = change == "start removing" ? SimulatedControllerMode.Removing : SimulatedControllerMode.Idle;
        Assert.Equal(expectedStarts == 2 ? SimulatedControllerMode.Adding : expectedMode, simulator.Management.Mode);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            !hub.IsRestartingPairing && (hub.OperationDeadline == simulator.Time.GetUtcNow() + NewDuration) == (exception is null) && hub.StopPairing_IsEnabled == (expectedStarts == 2));
    }

    [Fact]
    public async Task WhenASettingWasChangedDuringPairing_ThenARestartIsRefusedWithTheReasonAndTheHubReconnects()
    {
        // Arrange: the second connect waits, so that the reconnect is not complete.
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        var connects = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var time = new ObservedTimeProvider(simulator.Time);
        var hub = CreateHub(simulator, time);
        hub.TransportFactory = _ =>
        {
            if (Interlocked.Increment(ref connects) == 2)
            {
                gate.Task.Wait(TestTimeouts.Default);
            }

            return simulator;
        };
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(FirstDuration, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        hub.ConfigureLifeline = false;
        await hub.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var held = new HeldRestart(hub, time, beforeItGoesOn: null, CancellationToken.None);
        await held.IsHeld.WaitAsync(TestTimeouts.Default);

        // Act
        await simulator.WaitForStopAsync(AddFunction);
        simulator.Management.SendCallback(AddFunction, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref connects) == 2);
        held.Release();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => held.Call.WaitAsync(TestTimeouts.Default));
        gate.SetResult();

        // Assert
        Assert.Equal(Disconnected, exception.Message);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2);
        await WaitForReadyAsync(hub);
        Assert.Equal(1, simulator.CountStarts(AddFunction));
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Fact]
    public async Task WhenTheStateShowsTheEndOfTheFirstOperationAndItsRestartTogether_ThenStopPairingIsNeverDisabled()
    {
        // Arrange: a thread of the test holds its write of the state, so that the next write has both.
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        var time = new ObservedTimeProvider(simulator.Time);
        var observer = new WriteObserver(property =>
            property.Subject is ZWaveHub && property.Name is nameof(ZWaveHub.MayStillRemoveDevice) or nameof(ZWaveHub.CurrentOperation) or nameof(ZWaveHub.IsRestartingPairing));
        var hub = CreateHub(simulator, time, observer);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(FirstDuration, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsPairing == true);
        var writeHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var isEnabled = new ConcurrentQueue<bool>();
        var write = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            var thread = Environment.CurrentManagedThreadId;
            observer.Written = () =>
            {
                if (!writeHeld.Task.IsCompleted)
                {
                    if (!hub.MayStillRemoveDevice && Environment.CurrentManagedThreadId == thread)
                    {
                        writeHeld.SetResult();
                        writeReleased.Task.Wait(TestTimeouts.Default);
                    }
                }
                else
                {
                    isEnabled.Enqueue(hub.StopPairing_IsEnabled);
                }
            };

            // Again when another thread writes the state, which does this write instead.
            while (!writeHeld.Task.IsCompleted)
            {
                hub.MayStillRemoveDevice = true;
                hub.Operations.RefreshState();
            }
        });
        await writeHeld.Task.WaitAsync(TestTimeouts.Default);

        // Act: the stop comes before the restart, so it doesn't prevent it, and returns once the first operation ended.
        var stop = hub.StopPairingAsync(CancellationToken.None);
        var held = new HeldRestart(hub, time, beforeItGoesOn: null, CancellationToken.None);
        await held.IsHeld.WaitAsync(TestTimeouts.Default);
        await simulator.WaitForStopAsync(AddFunction);
        simulator.Management.SendCallback(AddFunction, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        await stop.WaitAsync(TestTimeouts.Default);
        writeReleased.SetResult();
        await write.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { CurrentOperation: ZWaveHubOperationKind.None, OperationBlockedReason: null, IsRestartingPairing: true });
        held.Release();
        await held.Call.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { IsPairing: true, IsRestartingPairing: false });

        // Assert
        Assert.NotEmpty(isEnabled);
        Assert.DoesNotContain(false, isEnabled);
        Assert.Equal(2, simulator.CountStarts(AddFunction));
    }

    [Fact]
    public async Task WhenTwoCallsRestartPairing_ThenOnlyTheLastOneStartsItAgain()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var replaced = hub.StartPairingAsync(FirstDuration, CancellationToken.None);
        await simulator.WaitForStopAsync(AddFunction);

        // Act
        var last = hub.StartPairingAsync(NewDuration, CancellationToken.None);
        simulator.Management.SendCallback(AddFunction, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        await last.WaitAsync(TestTimeouts.Default);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => replaced.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(StoppedOrReplaced, exception.Message);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.OperationDeadline == simulator.Time.GetUtcNow() + NewDuration);
        Assert.Equal(2, simulator.CountStarts(AddFunction));
        Assert.Equal(1, simulator.GetStops(AddFunction).Count(callbackId => callbackId != 0));
    }

    [Fact]
    public async Task WhenStopPairingAndTheEndOfTheFirstOperationRace_ThenNoPairingIsLeftRunning()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        for (var round = 0; round < 20; round++)
        {
            await WaitForReadyAsync(hub);
            simulator.Management.StopAnswer = null;
            await hub.StartPairingAsync(FirstDuration, CancellationToken.None).WaitAsync(TestTimeouts.Default);
            var stops = simulator.GetStops(AddFunction).Count(callbackId => callbackId != 0);
            var restart = hub.StartPairingAsync(NewDuration, CancellationToken.None);
            await simulator.WaitForStopAsync(AddFunction, stops + 1);
            simulator.Management.StopAnswer = SimulatedNetworkManagement.Done;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var answer = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                simulator.Management.SendCallback(AddFunction, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
            });
            var stop = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                return hub.StopPairingAsync(CancellationToken.None);
            });

            // Act
            gate.SetResult();
            await answer.WaitAsync(TestTimeouts.Default);
            await stop.WaitAsync(TestTimeouts.Default);
            var exception = await Record.ExceptionAsync(() => restart.WaitAsync(TestTimeouts.Default));

            // Assert: when the restart was faster, Stop Pairing stopped the new pairing.
            Assert.True(exception is null or InvalidOperationException, exception?.ToString());
            Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        }
    }

    private static SimulatedController CreateSimulator()
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        return simulator;
    }

    private static ZWaveHub CreateHub(SimulatedController simulator, TimeProvider? time = null, WriteObserver? observer = null) =>
        ZWaveTestHost.Create(
            simulator,
            configure: hub =>
            {
                hub.HomeId = SimulatedController.HomeId;
                hub.TimeProvider = time ?? hub.TimeProvider;
            },
            configureContext: context => context.WithService(() => observer ?? new WriteObserver(_ => false), _ => false)).Hub!;

    /// <summary>
    /// Restarts pairing, and holds the call when it starts to wait for the end of the first operation, after it stopped it.
    /// Once that operation ended, the released call goes on with the new reservation.
    /// </summary>
    private sealed class HeldRestart
    {
        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HeldRestart(ZWaveHub hub, ObservedTimeProvider time, Action? beforeItGoesOn, CancellationToken cancellationToken)
        {
            Call = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                var thread = Environment.CurrentManagedThreadId;
                time.CreatingTimer = dueTime =>
                {
                    if (dueTime == ZWaveHubOperations.StopTimeout && Environment.CurrentManagedThreadId == thread)
                    {
                        time.CreatingTimer = null;
                        _held.SetResult();
                        _released.Task.Wait(TestTimeouts.Default, CancellationToken.None);
                        beforeItGoesOn?.Invoke();
                    }
                };
                return hub.StartPairingAsync(NewDuration, cancellationToken);
            });
        }

        public Task Call { get; }

        public Task IsHeld => _held.Task;

        public void Release() => _released.SetResult();
    }
}
