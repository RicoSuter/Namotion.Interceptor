using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Tests.Decisions.Cars;

/// <summary>The car that is plugged in, next to its wallbox in "Right now" and in the widget. It is 14:03.</summary>
public class PluggedInCarTests
{
    [Fact]
    public async Task WhenNoCarIsSetUp_ThenNothingIsSaidAboutCars()
    {
        // Arrange
        await using var host = CreateHost();

        // Act & Assert
        Assert.Empty(host.RenderPage().FindAllById("energy-car"));
        Assert.Empty(host.RenderWidget().FindAllById("energy-decision-car"));
    }

    [Fact]
    public async Task WhenNoCarIsPluggedIn_ThenNoneIsShown()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session()] });
        SetCars(host, "Small car");
        host.Decide(LoadReasonKind.NotReady);

        // Act & Assert
        Assert.Equal("Charger left No car is plugged in.", host.RenderPage().Text("energy-decision"));
        Assert.Empty(host.RenderWidget().FindAllById("energy-decision-car"));
    }

    [Fact]
    public async Task WhenItsLevelIsEstimated_ThenItIsAboutAndHasItsAge()
    {
        // Arrange
        await using var host = CreateHost();
        SetCars(host, "Small car");
        host.Load.VehicleStatus = new VehicleStatus("Small car", 0.463m, UnknownReason: null, host.Time.GetUtcNow().AddHours(-2), ChargedEnergy: 3100m);

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Equal("Small car A guest About 46%, read 2 h ago", page.Text("energy-car"));
        Assert.Equal("Small car, about 46%, read 2 h ago", widget.Text("energy-decision-car"));
    }

    [Fact]
    public async Task WhenItsLevelIsNotKnown_ThenThePageSaysWhy()
    {
        // Arrange
        await using var host = CreateHost();
        SetCars(host, "Small car");
        host.Load.VehicleStatus = new VehicleStatus("Small car", Level: null, VehicleLevelUnknownReason.UnpluggedSinceReading, host.Time.GetUtcNow().AddHours(-2), ChargedEnergy: 0m);

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Equal("Small car A guest Level not known The car has not reported it since its last drive.", page.Text("energy-car"));
        Assert.Equal("Small car, level not known", widget.Text("energy-decision-car"));
    }

    [Fact]
    public async Task WhenTheOnlyCarHasNoStatusYet_ThenItIsStillThisCar()
    {
        // Arrange: right after the settings were saved.
        await using var host = CreateHost();
        SetCars(host, "Small car");

        // Act & Assert
        Assert.Equal("Small car", host.RenderWidget().Text("energy-decision-car"));
    }

    [Fact]
    public async Task WhenTheOnlyCarIsAtAnotherWallbox_ThenItIsNotThisCar()
    {
        // Arrange
        await using var host = CreateHost();
        SetCars(host, "Small car");
        host.Load.AreVehiclesElsewhere = true;

        // Act & Assert
        Assert.Equal("It is not known which car it is", host.RenderWidget().Text("energy-decision-car"));
        Assert.Equal("Which car is it? Small car A guest", host.RenderPage().Text("energy-car"));
    }

    [Theory]
    [InlineData(true, "Not charging since 09:15")]
    [InlineData(false, "Probably full since 09:15")]
    public async Task WhenTheCarPauses_ThenItIsOnlyFullWhenItsLevelDoesNotSayOtherwise(bool isBelowLimit, string expected)
    {
        // Arrange
        await using var host = CreateHost(TestResults.Session(isOpen: true, missingEnergy: 3200m, daysAgo: 0) with
        {
            Vehicle = new SessionVehicle("Small car", 0.2m, 0.3m) { IsReallyBelowLimit = isBelowLimit }
        });

        // Act & Assert
        Assert.Contains($"Really {expected}", host.RenderPage().Text("energy-decision"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenItIsNotClearWhichCarItIs_ThenThePageAsks()
    {
        // Arrange
        await using var host = CreateHost();
        SetCars(host, "Small car", "Family car");

        // Act
        var (page, widget) = (host.RenderPage(), host.RenderWidget());

        // Assert
        Assert.Equal("Which car is it? Small car Family car A guest", page.Text("energy-car"));
        Assert.Equal("It is not known which car it is", widget.Text("energy-decision-car"));
    }

    [Fact]
    public async Task WhenTheOwnerChoosesACarOrAGuest_ThenTheLoadKnowsItAndAnErrorIsShown()
    {
        // Arrange
        await using var host = CreateHost();
        host.Storage.IsSavingFailing = true;
        SetCars(host, "Small car", "Family car");
        var page = host.RenderPage();

        // Act
        await ChooseAsync("1");
        var car = host.Load.AssumedVehicle;
        await ChooseAsync("2");

        // Assert
        Assert.Equal(("Family car", null), (car, host.Load.AssumedVehicle));
        Assert.Equal("A guest", host.RenderWidget().Text("energy-decision-car"));
        Assert.Equal("Small car Family car A guest", page.Text("energy-car"));
        Assert.Equal(["The choice could not be saved. It holds, but is lost with a restart."], host.Messages.Distinct());

        Task ChooseAsync(string value) => page.InvokeAsync(() => page.Find("[data-testid=energy-car-choice]").ChangeAsync(value));
    }

    [Fact]
    public async Task WhenTheSameCarCountsAtTwoWallboxes_ThenThePageAsksWhichIsWhere()
    {
        // Arrange
        await using var host = CreateHost();
        SetCars(host, "Small car");
        var other = new ChargerLoad { Vehicles = new Dictionary<string, VehicleConfiguration> { ["Ours"] = new() { VehiclePath = "/Small car" } } };
        host.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(host.Manager.Loads) { ["Right"] = other };
        host.Load.VehicleStatus = new VehicleStatus("Small car", 0.4m, UnknownReason: null, TestResults.Now, ChargedEnergy: 0m);
        var page = host.RenderPage();
        var before = page.FindAllById("energy-car-twice").Count;

        // Act
        other.VehicleStatus = host.Load.VehicleStatus with { Name = "Ours" };
        await page.WaitForStateAsync(() => page.FindAllById("energy-car-twice").Count > 0);

        // Assert
        Assert.Equal((0, "It also counts as plugged in at Right. Choose which car is where."), (before, page.Text("energy-car-twice")));
    }

    [Theory]
    [InlineData(0.28, "Would charge at 11 kW The car is below the level that it should always have. It would have about 28% now.")]
    [InlineData(0.462, "Would charge at 11 kW The car is below the level that it should always have.")] // looks the same
    public async Task WhenTheCarWouldHaveAnotherLevel_ThenThatIsNextToTheReason(double level, string expected)
    {
        // Arrange
        var session = TestResults.Session(isOpen: true, missingEnergy: 3200m, daysAgo: 0);
        await using var host = CreateHost(session with
        {
            Vehicle = new SessionVehicle("Small car", 0.2m, 0.3m),
            Real = session.Real with { Level = 0.46m },
            WithManager = session.WithManager with { Level = (decimal)level }
        });
        SetCars(host, "Small car");
        host.Decide(LoadReasonKind.BelowMinimumLevel, 11_040m);

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.EndsWith(expected, page.Text("energy-decision"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Small car", "Small car", null)]
    [InlineData("Small car", "Family car", "The simulation takes it for \"Family car\".")]
    [InlineData("Small car", null, "The simulation cannot tell which car it is.")]
    [InlineData(null, "Small car", "The simulation takes it for \"Small car\".")]
    [InlineData(null, null, null)]
    public async Task WhenTheSimulationFollowsAnotherCarThanTheOwnerPicked_ThenThePageSaysSo(string? picked, string? simulated, string? expected)
    {
        // Arrange: the simulation only knows what the cars report.
        await using var host = CreateHost(TestResults.Session(isOpen: true, missingEnergy: 3200m, daysAgo: 0) with { Vehicle = new SessionVehicle(simulated, null, null) });
        SetCars(host, "Small car", "Family car");
        host.Load.VehicleSelection = new VehicleSelection { Name = picked };

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.EndsWith($"There is not enough spare solar power.{(expected is null ? null : $" {expected}")}", page.Text("energy-decision"), StringComparison.Ordinal);
    }

    private static EnergyPageTestHost CreateHost(SessionResult? session = null)
    {
        var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [session ?? TestResults.Session(isOpen: true, missingEnergy: 3200m, daysAgo: 0)] });
        host.Decide(LoadReasonKind.WaitingForSurplus);
        return host;
    }

    private static void SetCars(EnergyPageTestHost host, params string[] names) =>
        host.Load.Vehicles = names.ToDictionary(name => name, name => new VehicleConfiguration { VehiclePath = $"/{name}", Capacity = 50m });
}
