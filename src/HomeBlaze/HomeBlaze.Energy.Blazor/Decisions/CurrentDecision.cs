using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Decisions;

/// <summary>
/// What the energy manager would do with a charger at the end of the simulated time.
/// </summary>
/// <param name="Headline">What the car would do.</param>
/// <param name="Reason">Why, or null without a result.</param>
/// <param name="IsCharging">Whether the car would charge.</param>
/// <param name="IsFull">Whether the car does not charge because it has all its energy, whatever the reason is.</param>
internal sealed record CurrentDecision(string Headline, LoadReason? Reason, bool IsCharging, bool IsFull)
{
    /// <param name="load">The load with its simulated state.</param>
    /// <param name="hasFullCar">Whether the plugged in car has all its energy.</param>
    public static CurrentDecision Create(FlexibleLoadAdapter load, bool hasFullCar)
    {
        if (load is not { SimulatedPower: { } power, SimulatedReason: { } kind })
        {
            return new CurrentDecision("No result yet", null, IsCharging: false, IsFull: false);
        }

        var reason = new LoadReason(kind, load.SimulatedReasonUntil);
        if (power >= EnergyFormat.SmallestPower)
        {
            return new CurrentDecision($"Would charge at {EnergyFormat.Power(power)}", reason, IsCharging: true, IsFull: false);
        }

        return hasFullCar
            ? new CurrentDecision("Would be full", reason, IsCharging: false, IsFull: true)
            : new CurrentDecision(DescribeIdle(kind), reason, IsCharging: false, IsFull: false);
    }

    private static string DescribeIdle(LoadReasonKind kind) => kind switch
    {
        LoadReasonKind.NotReady => "Nothing to charge",
        LoadReasonKind.SwitchedOff => "Would stay off",
        _ when ReasonText.Waiting.Contains(kind) => "Would wait",
        _ => "Would take no power"
    };
}
