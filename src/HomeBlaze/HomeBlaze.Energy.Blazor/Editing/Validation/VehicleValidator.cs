using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks the cars of a wallbox that always charge to a minimum level.</summary>
internal static class VehicleValidator
{
    public static void Validate(ProblemList problems, ChargerLoadDraft load, string loadLabel, AddressValidator addresses)
    {
        problems.Require(
            Enum.IsDefined(load.WhenUnknown), load, nameof(load.WhenUnknown), $"{loadLabel}: unknown level", "Choose what the car does while its level is not known.");
        if (!load.HasMinimumLevel)
        {
            return;
        }

        foreach (var (index, vehicle) in load.Vehicles.Index())
        {
            var label = $"{loadLabel}: {SiteValidator.GetLabel("car", index, load.Vehicles.Count)}";
            addresses.Check(problems, vehicle, nameof(vehicle.VehiclePath), label, DeviceValueKind.Car, vehicle.VehiclePath);
            problems.Require(
                string.IsNullOrWhiteSpace(vehicle.VehiclePath) || load.Vehicles.Find(other => other.VehiclePath == vehicle.VehiclePath) == vehicle,
                vehicle, nameof(vehicle.VehiclePath), label, "This car is already there. Choose another one.");
            ValidateNumbers(problems, vehicle, label);
            ValidateName(problems, load, vehicle, label);
        }
    }

    private static void ValidateNumbers(ProblemList problems, VehicleDraft vehicle, string label)
    {
        if (vehicle.Capacity is null)
        {
            problems.AddMissing(vehicle, nameof(vehicle.Capacity), $"{label}, size of its battery", "Still needed.");
        }
        else
        {
            problems.RequireNumber(
                vehicle.Capacity > 0m, vehicle.Capacity, vehicle, nameof(vehicle.Capacity), $"{label}, size of its battery", "Enter a number above 0.");
        }

        problems.Require(
            vehicle.MinimumLevel is >= 0m and <= 1m, vehicle, nameof(vehicle.MinimumLevel), $"{label}, minimum level", "Enter a share from 0 to 100 %.");
        problems.Require(
            vehicle.Efficiency is > 0m and <= 1m, vehicle, nameof(vehicle.Efficiency), $"{label}, losses", "Enter a share from 0 to below 100 %.");
    }

    private static void ValidateName(ProblemList problems, ChargerLoadDraft load, VehicleDraft vehicle, string label)
    {
        if (string.IsNullOrWhiteSpace(vehicle.Name))
        {
            problems.AddMissing(vehicle, nameof(vehicle.Name), $"{label}, name", "Still needed.");
            return;
        }

        problems.Require(EntryName.IsValid(vehicle.Name), vehicle, nameof(vehicle.Name), $"{label}, name", LoadValidator.NameText);
        problems.Require(
            load.Vehicles.Find(other => other.Name == vehicle.Name) == vehicle, vehicle, nameof(vehicle.Name), $"{label}, name", "Another car here already has this name.");
    }
}
