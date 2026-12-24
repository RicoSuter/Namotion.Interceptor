using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;

namespace HomeBlaze.Energy.Blazor.Editing.Cables;

/// <summary>Names shared cables and their phases.</summary>
internal static class CircuitText
{
    /// <summary>The name with the limit, such as "Garage (20 A)".</summary>
    public static string GetName(CircuitDraft circuit)
    {
        var name = string.IsNullOrWhiteSpace(circuit.Name) ? "Cable without a name" : circuit.Name;
        return circuit.MaximumCurrent is { } current ? $"{name} ({current:0.##} A)" : name;
    }

    /// <summary>
    /// The number of phases that all wallboxes on a cable use, or null when there is none or they differ. As in the calculation, what a wallbox reports
    /// comes before its setting.
    /// </summary>
    public static int? GetPhases(CircuitDraft circuit, IEnumerable<ChargerLoadDraft> loads, DeviceValues values)
    {
        var phases = loads.Where(load => load.Circuit == circuit)
            .Select(load => values.FindSubject(load.ChargerPath) is IVehicleChargerState { ChargingPhases: { } reported and (1 or 3) } ? reported : load.Phases)
            .Distinct()
            .ToArray();
        return phases is [1 or 3] ? phases[0] : null;
    }
}
