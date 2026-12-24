using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Fields.Numbers;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Editing.Fields;

/// <summary>Says what a current means as a power, because amperes are only on fuses and data sheets.</summary>
internal static class CurrentText
{
    /// <summary>The current with its power, such as "16 A, about 11 kW with three phases", or null without one that can be calculated with.</summary>
    /// <param name="current">The current in each phase in A.</param>
    /// <param name="phases">The number of phases, 1 or 3.</param>
    /// <param name="voltage">The voltage of a phase in V.</param>
    public static string? Describe(decimal? current, int phases, decimal voltage)
    {
        if (current is not { } value || !NumberText.IsCalculable(value) || !NumberText.IsCalculable(voltage))
        {
            return null;
        }

        var name = phases == 1 ? "one phase" : "three phases";
        return $"{value:0.##} A, about {EnergyFormat.Power(value * phases * voltage)} with {name}.";
    }

    /// <summary>Gets the lowest current per phase in A that a wallbox can offer, or that of the standard while it does not report one.</summary>
    /// <param name="values">Resolves the address.</param>
    /// <param name="chargerPath">The address of the wallbox.</param>
    public static decimal GetMinimum(DeviceValues values, string? chargerPath) =>
        ChargerLoad.FindMinimumCurrent(values.FindSubject(chargerPath) as IVehicleChargerCurrentLimitState) ?? ChargerLoad.StandardMinimumCurrent;
}
