using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Vehicles;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Wallboxes.Cars;

/// <summary>The cars of a wallbox that always charge to a minimum level.</summary>
public class MinimumLevelSettingsTests
{
    private const string Switch = "input[data-testid=energy-field-HasMinimumLevel]";

    [Fact]
    public async Task WhenNoCarReportsItsLevel_ThenNothingIsSaidAboutIt()
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Remove("Car");

        // Act
        await using var host = new EditorTestHost(installation);

        // Assert
        Assert.Empty(host.Editor.FindAll(Switch));
        Assert.Empty(host.Editor.FindAllById("energy-car"));
    }

    [Fact]
    public async Task WhenItIsSwitchedOn_ThenTheOnlyCarIsChosenWithWhatIsKnownAboutIt()
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Car.EstimatedBatteryCapacity = 52_360m;
        installation.Car.Report(0.46m, installation.Time.GetUtcNow().AddHours(-2).AddMinutes(-40));
        await using var host = new EditorTestHost(installation);
        var before = host.Editor.FindAllById("energy-car").Count;

        // Act
        await SwitchAsync(host, true);
        var (level, wasValid) = (host.Editor.Text("energy-car-level"), host.Editor.Instance.IsValid);
        await host.SaveAsync();

        // Assert
        Assert.Equal((0, "Last level: 46%, read 2 h ago", true), (before, level, wasValid));
        Assert.Contains("The car estimates about 52.4 kWh. This is usually a few percent too low.", host.GetHelpTexts());
        var (name, vehicle) = Assert.Single(GetLoad(installation).Vehicles);
        Assert.Equal(("Small car", "/Car", 52.4m, 0.3m, 0.9m), (name, vehicle.VehiclePath, vehicle.Capacity, vehicle.MinimumLevel, vehicle.Efficiency));
        Assert.Equal(WhenUnknown.SurplusOnly, GetLoad(installation).WhenUnknown);
    }

    [Fact]
    public async Task WhenTheCarDoesNotKnowItsBattery_ThenTheOwnerIsToldWhereToFindTheSize()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation());

        // Act
        await SwitchAsync(host, true);

        // Assert
        Assert.Contains("Still needed. Usable size from its papers, often less than advertised.", host.GetHelpTexts());
        Assert.Equal(["Wallbox: car, size of its battery"], host.GetProblems());
        Assert.Equal("This car has not reported its level yet", host.Editor.Text("energy-car-level"));
    }

    [Fact]
    public async Task WhenThereAreSeveralCars_ThenTheOwnerChoosesOne()
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Add("Other", new TestCar { Title = "Family car" });
        await using var host = new EditorTestHost(installation);

        // Act
        await SwitchAsync(host, true);

        // Assert
        Assert.Equal(["Wallbox: car", "Wallbox: car, size of its battery"], host.GetProblems());
        Assert.Empty(host.Editor.Text("energy-car-level"));
    }

    [Fact]
    public async Task WhenAnotherCarIsAdded_ThenBothCanBeRemovedUntilOneIsLeft()
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Car.EstimatedBatteryCapacity = 52_360m;
        await using var host = new EditorTestHost(installation);
        await SwitchAsync(host, true);
        var alone = host.Editor.FindAllById("energy-remove-car").Count;

        // Act
        await host.ClickAsync("energy-add-car");
        var (both, problems) = (host.Editor.FindAllById("energy-remove-car").Count, host.GetProblems());
        await host.ClickAsync("energy-remove-car", index: 1);

        // Assert
        Assert.Equal((0, 2), (alone, both));
        Assert.Equal(["Wallbox: car 2", "Wallbox: car 2, size of its battery"], problems);
        Assert.Single(host.Editor.FindAllById("energy-car"));
        Assert.Empty(host.GetProblems());
    }

    [Fact]
    public async Task WhenItIsSwitchedOffAgain_ThenTheEntriesAreBackWhenItIsSwitchedOn()
    {
        // Arrange
        var installation = CreateInstallation();
        GetLoad(installation).Vehicles = new Dictionary<string, VehicleConfiguration> { ["Ours"] = new() { VehiclePath = "/Car", Capacity = 50m, MinimumLevel = 0.4m } };
        await using var host = new EditorTestHost(installation);

        // Act
        await SwitchAsync(host, false);
        var off = host.Editor.FindAllById("energy-car").Count;
        await SwitchAsync(host, true);

        // Assert
        Assert.Equal(0, off);
        Assert.Equal(("50", "Ours"), GetFields(host));
        Assert.Equal("40", host.FindInput(EditSection.Wallboxes, "MinimumLevel").GetAttribute("value"));
    }

    [Fact]
    public async Task WhenTheCarIsPluggedIn_ThenTheDialogShowsTheEstimateOfTheEnergyManager()
    {
        // Arrange
        var installation = CreateInstallation();
        var now = installation.Time.GetUtcNow();
        var load = GetLoad(installation);
        load.Vehicles = new Dictionary<string, VehicleConfiguration> { ["Ours"] = new() { VehiclePath = "/Car", Capacity = 50m } };
        load.VehicleStatus = new VehicleStatus("Ours", 0.456m, UnknownReason: null, now.AddMinutes(-125), ChargedEnergy: 3_120m);
        installation.Car.Report(0.4m, now.AddMinutes(-125));
        await using var host = new EditorTestHost(installation);

        // Act
        var estimated = host.Editor.Text("energy-car-level");
        load.VehicleStatus = new VehicleStatus("Ours", Level: null, VehicleLevelUnknownReason.NotPluggedIn, now, ChargedEnergy: 0m);
        await host.Editor.WaitForStateAsync(() => host.Editor.Text("energy-car-level") != estimated);

        // Assert
        Assert.Equal("Level now: about 46% (read 2 h ago, 3.1 kWh charged since)", estimated);
        Assert.Equal("Level now: not known. This car says that it is not plugged in, so another car seems to be here.", host.Editor.Text("energy-car-level"));
    }

    [Fact]
    public async Task WhenTheOwnerPicksACarMeanwhile_ThenTheSettingsAreNotChangedElsewhere()
    {
        // Arrange
        var installation = CreateInstallation();
        GetLoad(installation).Vehicles = new Dictionary<string, VehicleConfiguration> { ["Ours"] = new() { VehiclePath = "/Car", Capacity = 50m } };
        await using var host = new EditorTestHost(installation);

        // Act
        GetLoad(installation).VehicleSelection = new VehicleSelection { SelectedAt = installation.Time.GetUtcNow() };
        await host.SaveAsync();

        // Assert
        Assert.Empty(host.Editor.FindAllById("energy-edit-changed"));
        Assert.Equal(installation.Time.GetUtcNow(), GetLoad(installation).VehicleSelection?.SelectedAt);
    }

    private static TestInstallation CreateInstallation()
    {
        var installation = new TestInstallation();
        installation.Configure();
        return installation;
    }

    private static ChargerLoad GetLoad(TestInstallation installation) => (ChargerLoad)installation.Manager.Loads["Car"];

    private static Task SwitchAsync(EditorTestHost host, bool isOn) => host.Editor.Find(Switch).ChangeAsync(isOn);

    private static (string? Capacity, string? Name) GetFields(EditorTestHost host)
    {
        var car = host.Editor.FindAllById("energy-car")[0];
        return (car.QuerySelector("input[id$='-Capacity']")!.GetAttribute("value"), car.QuerySelector("input[id$='-Name']")!.GetAttribute("value"));
    }
}
