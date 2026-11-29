using System.Reactive.Subjects;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Inputs;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// A Generic Switch with the MomentarySwitch feature: each press of the Switch cluster is published as a
/// <see cref="ButtonEvent"/>. The press count of a multi-press stays available as the cluster's raw event.
/// </summary>
[InterceptorSubject]
public partial class MatterButton : MatterDevice, IButtonDevice, IObservable<ButtonEvent>
{
    private readonly Subject<ButtonEvent> _buttonEvents = new();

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

    internal override void OnEvent(MatterEvent matterEvent)
    {
        if (ToButtonState(matterEvent) is not { } buttonState)
        {
            return;
        }

        ButtonState = buttonState;
        _buttonEvents.OnNext(new ButtonEvent
        {
            Timestamp = matterEvent.Timestamp,
            DeviceId = matterEvent.DeviceId,
            Button = this,
            ButtonState = buttonState
        });
    }

    internal override void ClearReadings() => ButtonState = null;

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
