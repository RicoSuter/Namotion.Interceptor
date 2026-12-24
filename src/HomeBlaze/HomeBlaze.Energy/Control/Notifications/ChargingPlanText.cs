using System.Collections.Frozen;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Describes what a car does that was plugged in: what the energy manager really decided, and not what the settings say, because the car can be below
/// its minimum level or the charger not controlled.
/// </summary>
internal static class ChargingPlanText
{
    private const string WithSun = "It charges with your solar power.";
    private const string WaitsForSun = "It charges when there is enough solar power.";
    private const string AtOnce = "It charges at once.";

    private static readonly FrozenDictionary<LoadReasonKind, string> Texts = new Dictionary<LoadReasonKind, string>
    {
        [LoadReasonKind.Normal] = AtOnce,
        [LoadReasonKind.Fast] = AtOnce,
        [LoadReasonKind.BelowMinimumLevel] = "It charges at once, because it is below its minimum level.",
        [LoadReasonKind.UnknownLevel] = "It charges at once, because its charge level is not known.",
        [LoadReasonKind.OnSurplus] = WithSun,
        [LoadReasonKind.OnGridAllowance] = WithSun,
        [LoadReasonKind.KeptAtMinimum] = "It charges slowly, and faster with enough solar power.",
        [LoadReasonKind.LimitedByCircuit] = "The shared cable has no room for more.",
        [LoadReasonKind.WaitingForSurplus] = WaitsForSun,
        [LoadReasonKind.StartingSoon] = WaitsForSun,
        [LoadReasonKind.WaitingAfterStop] = WaitsForSun
    }.ToFrozenDictionary();

    /// <param name="load">The load with its published state, or null when it was removed.</param>
    public static string Create(FlexibleLoadAdapter? load)
    {
        if (load is { Mode: FlexibleLoadMode.Off } or { Control: LoadControlState.KeptOff })
        {
            return "It does not charge, because the wallbox is set to \"Never charge\" in the energy manager.";
        }

        return load?.ControlReason switch
        {
            null or LoadReasonKind.NotReady => DescribeWithoutReason(load),
            { } reason => Texts.GetValueOrDefault(reason, "It charges now.")
        };
    }

    // It steers without a reason when it does what the setting for missing data says.
    private static string DescribeWithoutReason(FlexibleLoadAdapter? load) => load switch
    {
        { Control: LoadControlState.TakingOver or LoadControlState.Steering, RequestedPower: 0m } =>
            "It waits, because a value that the energy manager needs is missing.",
        { Control: LoadControlState.TakingOver or LoadControlState.Steering, RequestedPower: not null } =>
            "It charges slowly, because a value that the energy manager needs is missing.",
        _ => "The energy manager does not control the wallbox now."
    };
}
