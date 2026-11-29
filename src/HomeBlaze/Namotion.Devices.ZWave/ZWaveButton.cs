using System.Reactive.Subjects;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Inputs;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// A scene of Central Scene. Key Pressed 1x to 5x is a <see cref="HomeBlaze.Abstractions.Inputs.ButtonState.Release"/>
/// with that press count; the first Key Held Down is <see cref="HomeBlaze.Abstractions.Inputs.ButtonState.Down"/>, the
/// next one <see cref="HomeBlaze.Abstractions.Inputs.ButtonState.Repeat"/>, and Key Released, or no further Key Held
/// Down within <see cref="HeldTimeout"/> (<see cref="SlowRefreshHeldTimeout"/> with Slow Refresh), is a
/// <see cref="HomeBlaze.Abstractions.Inputs.ButtonState.LongRelease"/>.
/// </summary>
[InterceptorSubject]
public partial class ZWaveButton : ZWaveComponent, IMultiPressButtonDevice, IObservable<ButtonEvent>, ITitleProvider, IIconProvider
{
    /// <summary>How long a held key counts as held without a further Key Held Down: twice the 200 ms refresh of Central Scene.</summary>
    public static readonly TimeSpan HeldTimeout = TimeSpan.FromMilliseconds(400);

    /// <summary>How long a held key counts as held with Slow Refresh, whose refresh is 55 s.</summary>
    public static readonly TimeSpan SlowRefreshHeldTimeout = TimeSpan.FromSeconds(60);

    private readonly Subject<ButtonEvent> _events = new();

    // Guards the state, the timer and the emission: the dispatch loop and the held timer both end a hold.
    private readonly Lock _lock = new();
    private ITimer? _heldTimer;
    private int _heldGeneration;
    private bool _isDisposed;

    internal ZWaveButton(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        ButtonState = HomeBlaze.Abstractions.Inputs.ButtonState.None;
        PressCount = null;
    }

    /// <inheritdoc />
    [State]
    public partial ButtonState? ButtonState { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial int? PressCount { get; internal set; }

    /// <summary>Gets the scene number.</summary>
    public int Scene => Key.Scene;

    /// <inheritdoc />
    [Derived]
    public string? Title => $"Button {Key.Scene}";

    /// <inheritdoc />
    [Derived]
    public string IconName => ButtonState is null or HomeBlaze.Abstractions.Inputs.ButtonState.None ? "RadioButtonUnchecked" : "RadioButtonChecked";

    /// <inheritdoc />
    public IDisposable Subscribe(IObserver<ButtonEvent> observer) => _events.Subscribe(observer);

    internal void Apply(CentralSceneNotification notification, DateTimeOffset timestamp)
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            LastUpdated = timestamp;
            switch (notification.KeyAttributes)
            {
                case CentralSceneKeyAttributes.KeyHeldDown:
                    if (ButtonState == HomeBlaze.Abstractions.Inputs.ButtonState.Down)
                    {
                        SetAndEmit(HomeBlaze.Abstractions.Inputs.ButtonState.Repeat, pressCount: null);
                    }
                    else if (!IsHeld)
                    {
                        SetAndEmit(HomeBlaze.Abstractions.Inputs.ButtonState.Down, pressCount: null);
                    }

                    StartHeldTimer(notification.SlowRefresh ? SlowRefreshHeldTimeout : HeldTimeout);
                    break;
                case CentralSceneKeyAttributes.KeyReleased:
                    if (IsHeld)
                    {
                        EndHold();
                    }

                    break;
                default:
                    if (notification.PressCount is { } pressCount)
                    {
                        if (IsHeld)
                        {
                            EndHold();
                        }

                        SetAndEmit(HomeBlaze.Abstractions.Inputs.ButtonState.Release, pressCount);
                        ResetToNone();
                    }

                    break;
            }
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_lock)
            {
                if (!_isDisposed)
                {
                    _isDisposed = true;
                    _heldTimer?.Dispose();
                    _heldTimer = null;
                    _events.OnCompleted();
                    _events.Dispose();
                }
            }
        }

        base.Dispose(disposing);
    }

    private bool IsHeld => ButtonState is HomeBlaze.Abstractions.Inputs.ButtonState.Down or HomeBlaze.Abstractions.Inputs.ButtonState.Repeat;

    // Called under _lock.
    private void StartHeldTimer(TimeSpan timeout)
    {
        _heldTimer?.Dispose();
        var generation = ++_heldGeneration;
        _heldTimer = Device.Hub.TimeProvider.CreateTimer(OnHeldTimeout, generation, timeout, Timeout.InfiniteTimeSpan);
    }

    private void OnHeldTimeout(object? state)
    {
        lock (_lock)
        {
            if (!_isDisposed && (int)state! == _heldGeneration && IsHeld)
            {
                EndHold();
            }
        }
    }

    // Called under _lock.
    private void EndHold()
    {
        _heldTimer?.Dispose();
        _heldTimer = null;
        _heldGeneration++;
        SetAndEmit(HomeBlaze.Abstractions.Inputs.ButtonState.LongRelease, pressCount: null);
        ResetToNone();
    }

    // Called under _lock. The count is set before the state, so that a reader of the Release state sees its count.
    private void SetAndEmit(ButtonState buttonState, int? pressCount)
    {
        PressCount = pressCount;
        ButtonState = buttonState;
        _events.OnNext(new ButtonEvent
        {
            Button = this,
            ButtonState = buttonState,
            PressCount = pressCount ?? 1,
            Timestamp = Device.Hub.TimeProvider.GetUtcNow(),
            DeviceId = $"zwave/{Device.NodeId}/buttons/{Key.Scene}"
        });
    }

    // Called under _lock.
    private void ResetToNone()
    {
        PressCount = null;
        ButtonState = HomeBlaze.Abstractions.Inputs.ButtonState.None;
    }
}
