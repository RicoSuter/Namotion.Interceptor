using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Devices;

/// <summary>Fills in what is known about the cars of a wallbox.</summary>
internal static class VehicleSuggestions
{
    private const string DefaultName = "Car";

    /// <summary>Creates a car for a wallbox, already chosen when there is only one.</summary>
    public static VehicleDraft Create(ChargerLoadDraft load, DeviceValues values)
    {
        var vehicle = new VehicleDraft(CreateName(load, DefaultName)) { IsNameSuggested = true };
        if (load.Vehicles.Count == 0 && values.Find(DeviceValueKind.Car) is [var single])
        {
            Choose(vehicle, load, single.Path, values);
            vehicle.IsSuggested = true;
        }

        return vehicle;
    }

    /// <summary>Chooses another car. What the owner has typed stays, the rest follows the car.</summary>
    /// <param name="vehicle">The car of the wallbox.</param>
    /// <param name="load">The wallbox.</param>
    /// <param name="path">The address, or null for none.</param>
    /// <param name="values">The values of the installation.</param>
    public static void Choose(VehicleDraft vehicle, ChargerLoadDraft load, string? path, DeviceValues values)
    {
        (vehicle.VehiclePath, vehicle.IsSuggested) = (path, false);
        if (vehicle.IsNameSuggested)
        {
            // Empty, so that its old name is not in the way.
            vehicle.Name = string.Empty;
            vehicle.Name = CreateName(load, path is null || values.FindSubject(path) is null ? DefaultName : values.GetName(DeviceValueKind.Car, path));
        }

        if (vehicle.Capacity is null || vehicle.IsCapacitySuggested)
        {
            vehicle.Capacity = values.FindBatteryCapacity(path);
            vehicle.IsCapacitySuggested = vehicle.Capacity is not null;
        }
    }

    private static string CreateName(ChargerLoadDraft load, string title) =>
        UniqueNames.Create(EntryName.Create(title) ?? DefaultName, load.Vehicles.Select(vehicle => vehicle.Name));
}
