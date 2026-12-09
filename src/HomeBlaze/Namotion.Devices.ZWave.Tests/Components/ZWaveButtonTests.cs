using HomeBlaze.Abstractions.Inputs;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Components;

public class ZWaveButtonTests
{
    private readonly FakeTimeProvider _time = new();

    [Theory]
    [InlineData(CentralSceneKeyAttributes.KeyPressed1Time, 1)]
    [InlineData(CentralSceneKeyAttributes.KeyPressed2Times, 2)]
    [InlineData(CentralSceneKeyAttributes.KeyPressed5Times, 5)]
    public void WhenAKeyIsPressed_ThenAReleaseWithThePressCountIsEmittedAndTheStateReturnsToNone(CentralSceneKeyAttributes keyAttributes, int pressCount)
    {
        // Arrange
        var (button, events) = CreateButton();

        // Act
        button.Apply(Notification(keyAttributes), _time.GetUtcNow());

        // Assert
        var buttonEvent = Assert.Single(events);
        Assert.Equal(ButtonState.Release, buttonEvent.ButtonState);
        Assert.Equal(pressCount, buttonEvent.PressCount);
        Assert.Equal("zwave/20/buttons/1", buttonEvent.DeviceId);
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenAKeyIsHeldAndReleased_ThenDownRepeatAndLongReleaseAreEmittedOnce()
    {
        // Arrange
        var (button, events) = CreateButton();

        // Act
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());
        var stateWhileHeld = button.ButtonState;
        button.Apply(Notification(CentralSceneKeyAttributes.KeyReleased), _time.GetUtcNow());

        // Assert
        Assert.Equal(ButtonState.Repeat, stateWhileHeld);
        Assert.Equal(new[] { ButtonState.Down, ButtonState.Repeat, ButtonState.LongRelease }, events.Select(item => item.ButtonState));
        Assert.All(events, item => Assert.Equal(1, item.PressCount));
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenAHeldKeySendsNoFurtherNotification_ThenALongReleaseIsEmittedAfter400Milliseconds()
    {
        // Arrange
        var (button, events) = CreateButton();
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());

        // Act
        _time.Advance(TimeSpan.FromMilliseconds(399));
        var countBefore = events.Count;
        _time.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.Equal(1, countBefore);
        Assert.Equal(ButtonState.LongRelease, events[^1].ButtonState);
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenAHeldKeyUsesSlowRefresh_ThenTheLongReleaseWaits60Seconds()
    {
        // Arrange
        var (button, events) = CreateButton();
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown, slowRefresh: true), _time.GetUtcNow());

        // Act
        _time.Advance(TimeSpan.FromSeconds(59));
        var countBefore = events.Count;
        _time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal(1, countBefore);
        Assert.Equal(ButtonState.LongRelease, events[^1].ButtonState);
    }

    [Fact]
    public void WhenTheKeyIsReleasedBeforeTheTimeout_ThenTheTimerEmitsNothing()
    {
        // Arrange
        var (button, events) = CreateButton();
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());
        button.Apply(Notification(CentralSceneKeyAttributes.KeyReleased), _time.GetUtcNow());

        // Act
        _time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease }, events.Select(item => item.ButtonState));
    }

    [Fact]
    public void WhenAKeyIsPressedWhileAHoldIsOpen_ThenTheHoldEndsWithALongReleaseFirst()
    {
        // Arrange
        var (button, events) = CreateButton();
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());

        // Act
        button.Apply(Notification(CentralSceneKeyAttributes.KeyPressed2Times), _time.GetUtcNow());

        // Assert
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease, ButtonState.Release }, events.Select(item => item.ButtonState));
        Assert.Equal(2, events[^1].PressCount);
    }

    [Fact]
    public void WhenAHoldEndsByReleaseOrTimeout_ThenTheLongReleaseCarriesPressCountOne()
    {
        // Arrange
        var (button, events) = CreateButton();
        var pressCountsDuringLongRelease = new List<int?>();
        button.Subscribe(buttonEvent =>
        {
            if (buttonEvent.ButtonState == ButtonState.LongRelease)
            {
                pressCountsDuringLongRelease.Add(button.PressCount);
            }
        });

        // Act
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());
        button.Apply(Notification(CentralSceneKeyAttributes.KeyReleased), _time.GetUtcNow());
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());
        _time.Advance(ZWaveButton.HeldTimeout);

        // Assert
        Assert.Equal(new int?[] { 1, 1 }, pressCountsDuringLongRelease);
        Assert.All(events.Where(item => item.ButtonState == ButtonState.LongRelease), item => Assert.Equal(1, item.PressCount));
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenTheButtonIsDisposed_ThenAPendingTimerEmitsNothingAndTheStreamCompletes()
    {
        // Arrange
        var (button, events) = CreateButton();
        var isCompleted = false;
        using var subscription = button.Subscribe(_ => { }, () => isCompleted = true);
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), _time.GetUtcNow());

        // Act
        button.Dispose();
        _time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Single(events);
        Assert.True(isCompleted);
    }

    [Fact]
    public void WhenAHeldTimerFiresAfterTheKeyWasReleased_ThenItEmitsNothing()
    {
        // Arrange
        var time = new CapturingTimeProvider();
        var button = new ZWaveButton(TestDevices.CreateDevice(20, time), new ZWaveComponentKey(ZWaveComponentKind.Button, 0, Scene: 1), ZWaveCommandClassId.CentralScene);
        var events = new List<ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), time.GetUtcNow());
        var staleTimer = Assert.Single(time.Timers);
        button.Apply(Notification(CentralSceneKeyAttributes.KeyReleased), time.GetUtcNow());
        button.Apply(Notification(CentralSceneKeyAttributes.KeyHeldDown), time.GetUtcNow());

        // Act
        staleTimer.Fire();

        // Assert
        Assert.True(staleTimer.IsDisposed);
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease, ButtonState.Down }, events.Select(item => item.ButtonState));
        Assert.Equal(ButtonState.Down, button.ButtonState);
    }

    [Fact]
    public void WhenTheButtonIsDisposedTwice_ThenTheSecondDisposeDoesNothing()
    {
        // Arrange
        var (button, _) = CreateButton();
        button.Dispose();

        // Act
        var exception = Record.Exception(button.Dispose);

        // Assert
        Assert.Null(exception);
    }

    private (ZWaveButton Button, List<ButtonEvent> Events) CreateButton()
    {
        var button = new ZWaveButton(TestDevices.CreateDevice(20, _time), new ZWaveComponentKey(ZWaveComponentKind.Button, 0, Scene: 1), ZWaveCommandClassId.CentralScene);
        var events = new List<ButtonEvent>();
        button.Subscribe(events.Add);
        return (button, events);
    }

    private static CentralSceneNotification Notification(CentralSceneKeyAttributes keyAttributes, bool slowRefresh = false) => new()
    {
        SceneNumber = 1,
        SequenceNumber = 0,
        KeyAttributes = keyAttributes,
        SlowRefresh = slowRefresh
    };
}
