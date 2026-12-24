using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>A car of a wallbox while it is edited.</summary>
public sealed class VehicleDraft : DraftItem
{
    internal VehicleDraft(string name)
        : this(name, new VehicleConfiguration())
    {
    }

    private VehicleDraft(string name, VehicleConfiguration vehicle)
    {
        Name = name;
        VehiclePath = vehicle.VehiclePath;
        Capacity = vehicle.Capacity;
        MinimumLevel = vehicle.MinimumLevel;
        Efficiency = vehicle.Efficiency;
    }

    /// <summary>The name in the configuration, under which the owner picks the car on the page.</summary>
    internal string Name { get; set; }

    internal string? VehiclePath { get; set; }

    /// <summary>In kWh.</summary>
    internal decimal? Capacity { get; set; }

    /// <summary>From 0 to 1.</summary>
    internal decimal MinimumLevel { get; set; }

    /// <summary>From 0 to 1.</summary>
    internal decimal Efficiency { get; set; }

    /// <summary>Whether the dialog has chosen the car and the owner has not changed it since.</summary>
    internal bool IsSuggested { get; set; }

    /// <summary>Whether the name follows the one of the chosen car, because the owner has not typed one.</summary>
    internal bool IsNameSuggested { get; set; }

    /// <summary>Whether the size is the one that the car estimates, because the owner has not typed one.</summary>
    internal bool IsCapacitySuggested { get; set; }

    internal static VehicleDraft From(string name, VehicleConfiguration vehicle) => new(name, vehicle);

    internal VehicleConfiguration ToConfiguration() => new()
    {
        VehiclePath = VehiclePath,
        Capacity = Capacity,
        MinimumLevel = MinimumLevel,
        Efficiency = Efficiency
    };
}
