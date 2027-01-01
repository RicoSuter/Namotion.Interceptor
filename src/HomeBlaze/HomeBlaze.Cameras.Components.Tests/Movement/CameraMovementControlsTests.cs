using System.Collections.Concurrent;
using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Components.Movement;
using HomeBlaze.Components.Tests.Access;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Namotion.Devices.RtspCameras;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.Movement;

/// <summary>Calls the controls as their script does, which does not run here.</summary>
public class CameraMovementControlsTests : BunitContext
{
    private const string MoveButtons = "[data-testid=camera-movement] button";

    private readonly TestScript _script = new();
    private readonly TestScript _module;
    private readonly TestUserPermissions _permissions = new();
    private readonly TestMovableCamera _camera = TestSubjects.Register(new TestMovableCamera());
    private readonly RecordingLogger _log = new();

    public CameraMovementControlsTests()
    {
        _module = new TestScript { Result = _script };
        Services.AddSingleton<ILogger<CameraMovementControls>>(_log);
        Services.AddSingleton<IUserPermissions>(_permissions);
        Services.AddSingleton<IJSRuntime>(new TestScript { Result = _module });
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    [Theory]
    [InlineData(true, true, true, "Tilt up,Pan left,Pan right,Tilt down,Zoom in,Zoom out")]
    [InlineData(true, true, false, "Tilt up,Pan left,Pan right,Tilt down")]
    [InlineData(true, false, false, "Pan left,Pan right")]
    [InlineData(false, true, true, "Tilt up,Tilt down,Zoom in,Zoom out")]
    [InlineData(false, false, true, "Zoom in,Zoom out")]
    public async Task WhenCameraCanMove_ThenAToggleShowsAndHidesTheButtonsForItOnceTheScriptRuns(bool canPan, bool canTilt, bool canZoom, string expected)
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
        await controls.WaitForAssertionAsync(() => Assert.Equal("Move the camera", FindToggle(controls).GetAttribute("aria-label")), TestTimeouts.Default);
        Assert.Equal("Move the camera", FindToggle(controls).GetAttribute("title"));
        Assert.Equal("false", FindToggle(controls).GetAttribute("aria-pressed"));
        Assert.Empty(controls.FindAll(MoveButtons));

        // Act
        await FindToggle(controls).ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal("true", FindToggle(controls).GetAttribute("aria-pressed"));
        Assert.Equal(expected.Split(','), controls.FindAll(MoveButtons).Select(button => button.GetAttribute("aria-label")));

        // Act
        await FindToggle(controls).ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal("false", FindToggle(controls).GetAttribute("aria-pressed"));
        Assert.Empty(controls.FindAll(MoveButtons));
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
    public async Task WhenCameraCannotMoveButSaysWhatToDo_ThenTheToggleShowsThatWithoutButtonsAndScript()
    {
        // Arrange
        var controls = RenderControls();

        // Act
        await controls.InvokeAsync(() => _camera.Capabilities.SetResult(new() { Hint = "Turn on ONVIF." }));

        // Assert
        await controls.WaitForAssertionAsync(() => FindToggle(controls), TestTimeouts.Default);
        Assert.Empty(controls.FindAll("[role=alert]"));

        // Act
        await FindToggle(controls).ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal("Turn on ONVIF.", controls.Find("[role=alert]").TextContent.Trim());
        Assert.Empty(controls.FindAll(MoveButtons));
        Assert.Empty(controls.FindAll("[role=group]"));
        Assert.Empty(_module.Calls);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenButtonsAreHidden_ThenTheMessageOfAMoveIsGoneAlsoWhenTheyShowAgain(bool isHiddenBeforeTheMoveFails)
    {
        // Arrange
        var controls = await RenderButtonsAsync();
        _camera.Failure = new CameraException("The camera did not answer.");
        if (isHiddenBeforeTheMoveFails)
        {
            await FindToggle(controls).ClickAsync(new MouseEventArgs());
        }

        await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.Left));

        // Act
        if (!isHiddenBeforeTheMoveFails)
        {
            await FindToggle(controls).ClickAsync(new MouseEventArgs());
        }

        // Assert
        Assert.Empty(controls.FindAll("[role=alert]"));

        // Act
        await FindToggle(controls).ClickAsync(new MouseEventArgs());

        // Assert
        Assert.NotEmpty(controls.FindAll(MoveButtons));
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
        await controls.WaitForAssertionAsync(() => FindToggle(controls), TestTimeouts.Default);
        await FindToggle(controls).ClickAsync(new MouseEventArgs());
        return controls;
    }

    private static IElement FindToggle(IRenderedComponent<CameraMovementControls> controls) => controls.Find("[data-testid=camera-movement-toggle]");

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
