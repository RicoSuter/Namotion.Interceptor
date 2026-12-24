using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Blazor.Control.Live;

/// <summary>
/// What a wallbox really does now, and why, while the energy manager controls it or is giving it back. Everything else that the owner should know is in the
/// <see cref="FlexibleLoadAdapter.ControlNotices"/>, whose sentences the page shows behind it.
/// </summary>
/// <param name="Headline">What it does, from its device.</param>
/// <param name="Reason">Why, or null when the notices say it.</param>
internal sealed record LiveLoad(string Headline, string? Reason)
{
    /// <param name="load">The load with what the control has published.</param>
    /// <param name="device">Its device.</param>
    /// <param name="now">The current time.</param>
    /// <param name="formatTime">Formats a time of day.</param>
    /// <param name="hasBattery">Whether the house has a battery.</param>
    /// <param name="isActive">Whether the energy manager controls wallboxes now.</param>
    public static LiveLoad Create(FlexibleLoadAdapter load, LiveDevice device, DateTimeOffset now, Func<DateTimeOffset, string> formatTime, bool hasBattery, bool isActive = false) => device switch
    {
        { IsFound: false } => new LiveLoad("Was not found", "Choose it again in the settings, or wait until HomeBlaze has loaded it. If the car there was paused, it stays paused until then."),
        { IsUnreachable: true } => new LiveLoad("Cannot be reached", Reason: null),
        { IsPluggedIn: false } => new LiveLoad("No car is plugged in", Reason: null),
        _ => new LiveLoad(DescribeDevice(load, device), DescribeControl(load, device, now, formatTime, hasBattery, isActive))
    };

    private static string DescribeDevice(FlexibleLoadAdapter load, LiveDevice device)
    {
        var mustWait = load is { RequestedPower: 0m, Mode: not FlexibleLoadMode.Off };
        if (device.IsCharging)
        {
            return mustWait ? "Pauses now" : $"Charging at {EnergyFormat.Power(device.Power!.Value)}";
        }

        var idle = device.IsPaused ? "Paused" : "Not charging";
        return mustWait ? "Waits" : idle;
    }

    private static string? DescribeControl(
        FlexibleLoadAdapter load, LiveDevice device, DateTimeOffset now, Func<DateTimeOffset, string> formatTime, bool hasBattery, bool isActive) => load.Control switch
        {
            LoadControlState.TakingOver => "The energy manager is about to control it.",
            LoadControlState.GivingBack => "The energy manager gives it back to what you have set. This can take some minutes.",
            LoadControlState.Steering => DescribeDecision(load, device, now, formatTime, hasBattery),
            _ when load.ControlNotices.Length > 0 => null,
            _ when load.Mode == FlexibleLoadMode.Normal => "It is set to \"At once, as today\", so the energy manager leaves it alone.",

            // The car was plugged in after the last step.
            _ when isActive && load.Mode == FlexibleLoadMode.Optimize && load.CanBeControlled() != false => "The energy manager is about to control it.",
            _ => "The energy manager does not control it now."
        };

    private static string? DescribeDecision(FlexibleLoadAdapter load, LiveDevice device, DateTimeOffset now, Func<DateTimeOffset, string> formatTime, bool hasBattery)
    {
        // The power is from this moment, and the control decides only every 30 s, so it cannot say this.
        if (StandsStill(load, device))
        {
            return device.IsPaused
                ? "The wallbox says that it is paused. The energy manager starts it within about 6 minutes, unless somebody else has paused it in the meantime."
                : "The car takes no power yet, or it is full.";
        }

        // The state is some seconds old, so what it announces can already be over.
        var until = load.ControlReasonUntil > now ? formatTime(load.ControlReasonUntil.Value) : null;
        return load.ControlReason is { } kind && (kind != LoadReasonKind.DrawsLess || !IsExplained(load)) ? ReasonText.DescribeLive(kind, until, hasBattery) : null;
    }

    private static bool StandsStill(FlexibleLoadAdapter load, LiveDevice device)
    {
        if (load.RequestedPower == 0m || device.IsCharging || IsExplained(load))
        {
            return false;
        }

        return device.IsPaused || load.ControlReason != LoadReasonKind.DrawsLess;
    }

    // A warning says what else is wrong, but not why the car does what it does.
    private static bool IsExplained(FlexibleLoadAdapter load) => load.ControlNotices.Any(notice => notice.Kind == ControlNoticeKind.Information);
}
