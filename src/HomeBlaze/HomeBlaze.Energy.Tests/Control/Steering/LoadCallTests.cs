using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Control.Steering;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Tests.Control.Steering;

public sealed class LoadCallTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly TestDataDirectory _data = new();

    [Fact]
    public async Task WhenACommandIsSent_ThenEverythingAboutItWasSavedBefore()
    {
        // Arrange
        var memory = new DeviceMemory(new ControlStore(_data.DataDirectory), new SavedLoad { DevicePath = "/Heater" });
        SavedLoad? savedBefore = null;
        var load = new SwitchedLoad { Switching = () => savedBefore = new ControlStore(_data.DataDirectory).FindLoad("/Heater") };

        // Act
        using var call = new LoadCall(load, LoadSetpoint.Off, memory, _time);
        var result = await call.Completion;

        // Assert: after a crash now, it is not known whether the command was sent.
        Assert.Equal((true, null), (result.WasSent, result.Error));
        Assert.Equal((LoadSetpointKind.Off, _time.GetUtcNow(), "was on"), (savedBefore!.SetpointKind, savedBefore.SentAt, savedBefore.Changes));
    }

    [Fact]
    public async Task WhenACallWasAbandoned_ThenItSavesNothingAnymore()
    {
        // Arrange
        var memory = new DeviceMemory(new ControlStore(_data.DataDirectory), new SavedLoad { DevicePath = "/Heater" });
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var call = new LoadCall(new SwitchedLoad { Answer = gate.Task }, LoadSetpoint.Off, memory, _time);
        Assert.Null(call.FindResult());
        _time.Advance(TimeSpan.FromMinutes(2.5));

        // Act
        var result = call.FindResult();
        gate.SetResult();
        var late = await call.Completion;

        // Assert
        Assert.IsType<TimeoutException>(result!.Error);
        Assert.NotNull(late.Error);
        Assert.False(memory.Current.HasChanges);
        Assert.Empty(_data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenACallIsAbandonedBeforeItsTimeout_ThenItIsCanceledAndCanStillEnd()
    {
        // Arrange
        var memory = new DeviceMemory(new ControlStore(_data.DataDirectory), new SavedLoad { DevicePath = "/Heater" });
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = new SwitchedLoad { Answer = gate.Task };
        var call = new LoadCall(load, LoadSetpoint.Off, memory, _time);
        await AsyncTestHelpers.WaitUntilAsync(() => load.CancellationToken.CanBeCanceled);

        // Act
        call.Abandon();
        call.Dispose();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => load.CancellationToken.IsCancellationRequested);
        gate.SetResult();
        Assert.NotNull((await call.Completion).Error);
        Assert.Equal(0, load.SwitchCount);
    }

    public void Dispose() => _data.Dispose();
}
