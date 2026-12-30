using System.Collections.Concurrent;
using Bunit;
using HomeBlaze.Cameras.Components.Movement;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using Namotion.Devices.RtspCameras;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.Movement;

/// <summary>Calls the controls as their script does, which does not run here.</summary>
public class CameraMovementControlsTests : BunitContext
{
    private readonly TestScript _script = new();
    private readonly TestScript _module;
    private readonly TestMovableCamera _camera = new();
    private readonly RecordingLogger _log = new();
    private readonly FakeTimeProvider _time = new();

    public CameraMovementControlsTests()
    {
        _module = new TestScript { Result = _script };
        Services.AddSingleton<ILogger<CameraMovementControls>>(_log);
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<IJSRuntime>(new TestScript { Result = _module });
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    [Theory]
    [InlineData(true, true, true, "Tilt up,Pan left,Pan right,Tilt down,Zoom in,Zoom out")]
    [InlineData(true, true, false, "Tilt up,Pan left,Pan right,Tilt down")]
    [InlineData(true, false, false, "Pan left,Pan right")]
    [InlineData(false, true, true, "Tilt up,Tilt down,Zoom in,Zoom out")]
    [InlineData(false, false, true, "Zoom in,Zoom out")]
    public async Task WhenCameraCanMove_ThenItGetsTheButtonsForItOnceTheScriptRuns(bool canPan, bool canTilt, bool canZoom, string expected)
    {
        // Arrange
        var start = new TaskCompletionSource();
        _module.Running = start.Task;
        var controls = RenderControls();

        // Act
        _camera.Capabilities.SetResult(new() { CanPan = canPan, CanTilt = canTilt, CanZoom = canZoom });

        // Assert: a button that does nothing yet would be worse than none.
        await AsyncTestHelpers.WaitUntilAsync(() => _module.Calls.Contains("watchButtons"));
        Assert.Empty(controls.FindAll("button"));

        // Act
        start.SetResult();

        // Assert
        await controls.WaitForAssertionAsync(
            () => Assert.Equal(expected.Split(','), controls.FindAll("button").Select(button => button.GetAttribute("aria-label"))), TestTimeouts.Default);
        Assert.Equal(1, _camera.CapabilitiesRequestCount);
    }

    [Fact]
    public async Task WhenCameraCannotMove_ThenThereAreNoButtonsAndNoScript()
    {
        // Arrange
        var controls = RenderControls();

        // Act
        await controls.InvokeAsync(() => _camera.Capabilities.SetResult(new()));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _camera.CapabilitiesRequestCount == 1);
        Assert.Empty(controls.FindAll("button"));
        Assert.Empty(_module.Calls);
        Assert.Empty(_log.Warnings);
    }

    [Fact]
    public async Task WhenCameraDoesNotSayWhatItCanMove_ThenThereAreNoButtonsAndTheCauseIsLogged()
    {
        // Arrange
        var controls = RenderControls();

        // Act
        _camera.Capabilities.SetException(new CameraException("The camera did not answer."));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _log.Warnings.Count == 1);
        Assert.Equal("The camera did not answer.", Assert.Single(_log.Warnings)!.Message);
        Assert.Empty(controls.FindAll("button"));
    }

    [Theory]
    [InlineData(CameraMovementDirection.Left, "-0.5 0 0")]
    [InlineData(CameraMovementDirection.Right, "0.5 0 0")]
    [InlineData(CameraMovementDirection.Up, "0 0.5 0")]
    [InlineData(CameraMovementDirection.Down, "0 -0.5 0")]
    [InlineData(CameraMovementDirection.In, "0 0 0.5")]
    [InlineData(CameraMovementDirection.Out, "0 0 -0.5")]
    public async Task WhenButtonIsHeldAndReleased_ThenTheCameraMovesThatWayAndStops(CameraMovementDirection direction, string expected)
    {
        // Arrange
        var controls = await RenderButtonsAsync();

        // Act
        var isMoving = await controls.InvokeAsync(() => controls.Instance.MoveAsync(direction));
        await controls.InvokeAsync(controls.Instance.StopAsync);

        // Assert
        Assert.True(isMoving);
        Assert.Equal([expected, "Stop"], _camera.Calls);
    }

    [Fact]
    public async Task WhenMoveFails_ThenItsMessageShowsUntilTheNextMove()
    {
        // Arrange
        var controls = await RenderButtonsAsync();
        _camera.Failure = new CameraException("The camera refused the login.");

        // Act & Assert
        Assert.False(await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Left)));
        Assert.Equal("The camera refused the login.", controls.Find("[role=alert]").TextContent.Trim());

        // Act & Assert
        _camera.Failure = null;
        Assert.True(await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Left)));
        Assert.Empty(controls.FindAll("[role=alert]"));
    }

    [Fact]
    public async Task WhenStopFails_ThenItIsOnlyLogged()
    {
        // Arrange
        var controls = await RenderButtonsAsync();
        _camera.Failure = new CameraException("The camera did not answer.");

        // Act
        await controls.InvokeAsync(controls.Instance.StopAsync);

        // Assert
        Assert.Equal("The camera did not answer.", Assert.Single(_log.Warnings)!.Message);
        Assert.Empty(controls.FindAll("[role=alert]"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenControlsAreGoneWhileTheCameraMoves_ThenItIsStoppedAndNotMovedAgain(bool isScriptGone)
    {
        // Arrange
        var controls = await RenderButtonsAsync();
        await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Up));
        var instance = controls.Instance;
        _script.Failure = isScriptGone ? new JSDisconnectedException("The circuit is gone.") : null;

        // Act
        await DisposeComponentsAsync();
        var isMoving = await instance.MoveAsync(CameraMovementDirection.Up);

        // Assert
        Assert.False(isMoving);
        Assert.Equal(["0 0.5 0", "Stop"], _camera.Calls);
        Assert.Contains("dispose", _script.Calls);
    }

    [Theory]
    [InlineData(1.9, true)]
    [InlineData(2, false)]
    public async Task WhenControlsAreGoneAndNoStopArrived_ThenTheCameraIsStoppedOnlyWhileItsMoveCanStillRun(double seconds, bool isStopped)
    {
        // Arrange: the connection broke before the button was released.
        var controls = await RenderButtonsAsync();
        await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Up));
        _time.Advance(TimeSpan.FromSeconds(seconds));

        // Act
        await DisposeComponentsAsync();

        // Assert: later, another person can be moving the camera.
        Assert.Equal(isStopped, _camera.Calls.Contains("Stop"));
    }

    [Fact]
    public async Task WhenControlsAreGoneBeforeTheLastMoveIsAnswered_ThenTheCameraIsStoppedHoweverLongItTakes()
    {
        // Arrange: a first press is answered while the camera has not answered the second one.
        var controls = await RenderButtonsAsync();
        var firstAnswer = new TaskCompletionSource();
        var secondAnswer = new TaskCompletionSource();
        _camera.Answering = firstAnswer.Task;
        var firstMove = controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Up));
        await controls.InvokeAsync(controls.Instance.StopAsync);
        _camera.Answering = secondAnswer.Task;
        var secondMove = controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Down));
        firstAnswer.SetResult();
        await firstMove;
        _time.Advance(TimeSpan.FromSeconds(10));

        // Act
        await DisposeComponentsAsync();
        secondAnswer.SetResult();
        await secondMove;

        // Assert
        Assert.Equal(["0 0.5 0", "Stop", "0 -0.5 0", "Stop"], _camera.Calls);
    }

    [Fact]
    public async Task WhenControlsAreGoneAfterTheCameraStopped_ThenItIsNotStoppedAgain()
    {
        // Arrange
        var controls = await RenderButtonsAsync();
        await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Up));
        await controls.InvokeAsync(controls.Instance.StopAsync);

        // Act
        await DisposeComponentsAsync();

        // Assert: another person can be moving the camera.
        Assert.Equal(["0 0.5 0", "Stop"], _camera.Calls);
        Assert.True(_script.IsReleased);
        Assert.True(_module.IsReleased);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenControlsAreGoneBeforeTheirButtonsShow_ThenNothingIsLeftBehind(bool isScriptStarting)
    {
        // Arrange
        var start = new TaskCompletionSource();
        _module.Running = start.Task;
        RenderControls();
        if (isScriptStarting)
        {
            _camera.Capabilities.SetResult(new() { CanZoom = true });
            await AsyncTestHelpers.WaitUntilAsync(() => _module.Calls.Contains("watchButtons"));
        }

        // Act
        await DisposeComponentsAsync();
        start.SetResult();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _script.IsReleased == isScriptStarting && _module.IsReleased == isScriptStarting);
        Assert.Empty(_log.Warnings);
        Assert.Empty(_camera.Calls);
    }

    private IRenderedComponent<CameraMovementControls> RenderControls() =>
        Render<CameraMovementControls>(parameters => parameters.Add(component => component.Controller, _camera));

    private async Task<IRenderedComponent<CameraMovementControls>> RenderButtonsAsync()
    {
        _camera.Capabilities.SetResult(new() { CanPan = true, CanTilt = true, CanZoom = true });
        var controls = RenderControls();
        await controls.WaitForAssertionAsync(() => controls.Find("button"), TestTimeouts.Default);
        return controls;
    }

    private sealed class RecordingLogger : ILogger<CameraMovementControls>
    {
        /// <summary>The exception of each warning.</summary>
        public ConcurrentQueue<Exception?> Warnings { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Enqueue(exception);
            }
        }
    }
}
