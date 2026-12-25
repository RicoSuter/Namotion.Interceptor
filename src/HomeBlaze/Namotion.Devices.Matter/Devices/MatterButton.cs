using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Inputs;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Runtime;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices;

/// <summary>
/// A Generic Switch with the MomentarySwitch feature: each press of the Switch cluster is published as a
/// <see cref="ButtonEvent"/>, and after a release the state is <see cref="HomeBlaze.Abstractions.Inputs.ButtonState.None"/>.
/// The press count of a multi-press stays available as the cluster's raw event.
/// </summary>
[InterceptorSubject]
public partial class MatterButton : MatterDevice, IButtonDevice, IObservable<ButtonEvent>
{
    private readonly MatterEventSubject<ButtonEvent> _buttonEvents = new();

    internal MatterButton(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    /// <inheritdoc />
    [State]
    public partial ButtonState? ButtonState { get; internal set; }

    [Derived]
    public override string? IconName => ButtonState is not null and not HomeBlaze.Abstractions.Inputs.ButtonState.None
        ? "RadioButtonChecked"
        : "RadioButtonUnchecked";

    public IDisposable Subscribe(IObserver<ButtonEvent> observer) => _buttonEvents.Subscribe(observer);

    internal override void OnEvent(MatterEvent matterEvent, ILogger logger)
    {
        if (ToButtonState(matterEvent) is not { } buttonState)
        {
            return;
        }

        // While unavailable, the state stays null like every reading; the press is still published.
        var isConnected = IsConnected;
        if (isConnected)
        {
            ButtonState = buttonState;
        }

        _buttonEvents.Publish(new ButtonEvent
        {
            Timestamp = matterEvent.Timestamp,
            DeviceId = matterEvent.DeviceId,
            Button = this,
            ButtonState = buttonState
        }, logger);

        // A released button is no longer pressed, so its state returns to None, as with the other button devices.
        if (isConnected && buttonState is HomeBlaze.Abstractions.Inputs.ButtonState.Release or HomeBlaze.Abstractions.Inputs.ButtonState.LongRelease)
        {
            ButtonState = HomeBlaze.Abstractions.Inputs.ButtonState.None;
        }
    }

    internal override void ClearReadings() => ButtonState = null;

    // A press that is still held keeps its state when a node update applies.
    internal override void RestoreReadings() => ButtonState ??= HomeBlaze.Abstractions.Inputs.ButtonState.None;

    internal override void CompleteEvents(ILogger logger)
    {
        base.CompleteEvents(logger);
        _buttonEvents.Complete(logger);
    }

    private ButtonState? ToButtonState(MatterEvent matterEvent) => matterEvent switch
    {
        SwitchInitialPressEvent => HomeBlaze.Abstractions.Inputs.ButtonState.Down,
        SwitchLongPressEvent => HomeBlaze.Abstractions.Inputs.ButtonState.Repeat,
        SwitchShortReleaseEvent => HomeBlaze.Abstractions.Inputs.ButtonState.Release,
        SwitchLongReleaseEvent => HomeBlaze.Abstractions.Inputs.ButtonState.LongRelease,

        // A switch without MomentarySwitchRelease sends no ShortRelease, so the completed multi-press is the release.
        SwitchMultiPressCompleteEvent when GetCluster<SwitchCluster>(Switch.Id)?.HasFeature((uint)Switch.Feature.MomentarySwitchRelease) == false
            => HomeBlaze.Abstractions.Inputs.ButtonState.Release,
        _ => null
    };
}
