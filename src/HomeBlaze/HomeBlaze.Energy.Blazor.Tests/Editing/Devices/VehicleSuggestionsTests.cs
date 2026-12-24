using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Devices;

public class VehicleSuggestionsTests
{
    private readonly TestInstallation _installation = new();
    private readonly ChargerLoadDraft _load = new("Wallbox");

    public VehicleSuggestionsTests()
    {
        _installation.Car.EstimatedBatteryCapacity = 52_360m;
        _installation.Add("Other", new TestCar { Title = "Family/car", EstimatedBatteryCapacity = 71_000m });
        _installation.Add("Silent", new TestCar());
    }

    [Fact]
    public void WhenTheOwnerChoosesAnotherCar_ThenTheNameAndTheSizeFollowIt()
    {
        // Arrange
        var vehicle = AddVehicle();

        // Act & Assert
        Assert.Equal(("Car", null, false), (vehicle.Name, vehicle.Capacity, vehicle.IsSuggested));
        Choose(vehicle, "/Car");
        Assert.Equal(("Small car", 52.4m), (vehicle.Name, vehicle.Capacity));
        Choose(vehicle, "/Other");
        Assert.Equal(("Family car", 71m), (vehicle.Name, vehicle.Capacity));
        Choose(vehicle, "/Silent");
        Assert.Equal(("Silent", null), (vehicle.Name, vehicle.Capacity));
        Choose(vehicle, "/Gone");
        Assert.Equal("Car", vehicle.Name);
    }

    [Fact]
    public void WhenTheOwnerHasTypedTheNameAndTheSize_ThenTheyStay()
    {
        // Arrange
        var vehicle = AddVehicle();
        Choose(vehicle, "/Car");

        // Act
        (vehicle.Name, vehicle.IsNameSuggested) = ("Ours", false);
        (vehicle.Capacity, vehicle.IsCapacitySuggested) = (50m, false);
        Choose(vehicle, "/Other");

        // Assert
        Assert.Equal(("Ours", 50m, "/Other"), (vehicle.Name, vehicle.Capacity, vehicle.VehiclePath));
    }

    [Fact]
    public void WhenTwoCarsHaveTheSameTitle_ThenTheirNamesDiffer()
    {
        // Arrange
        _installation.Add("Third", new TestCar { Title = "Small car" });

        // Act
        Choose(AddVehicle(), "/Car");
        Choose(AddVehicle(), "/Third");
        Choose(_load.Vehicles[1], "/Third");

        // Assert
        Assert.Equal(["Small car", "Small car 2"], _load.Vehicles.Select(vehicle => vehicle.Name));
    }

    private VehicleDraft AddVehicle()
    {
        var vehicle = VehicleSuggestions.Create(_load, _installation.Values);
        _load.Vehicles.Add(vehicle);
        return vehicle;
    }

    private void Choose(VehicleDraft vehicle, string path) => VehicleSuggestions.Choose(vehicle, _load, path, _installation.Values);
}
