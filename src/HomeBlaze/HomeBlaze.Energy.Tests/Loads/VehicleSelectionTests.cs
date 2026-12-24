using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Loads;

/// <summary>
/// The owner picks the car at a charger with several cars. A car is plugged in from 7 h to 19 h after the start of every test.
/// </summary>
public class VehicleSelectionTests
{
    [Fact]
    public void WhenThereIsASingleCar_ThenItIsAlwaysAssumed()
    {
        // Act & Assert
        Assert.Equal("Small", CreateLoad("Small").AssumedVehicle);
        Assert.Null(CreateLoad().AssumedVehicle);
    }

    [Fact]
    public async Task WhenThereAreSeveralCars_ThenThePickedOneIsAssumed()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = CreateLoad("Small", "Large");
        host.Add("Storage", new TestStorage(host.CreateSerializer()) { Manager = CreateManager(host, load) });
        Assert.Null(load.AssumedVehicle);

        // Act & Assert
        await load.SelectVehicleAsync("Large", CancellationToken.None);
        Assert.Equal("Large", load.AssumedVehicle);

        await load.SelectGuestAsync(CancellationToken.None);
        Assert.Equal((null, new VehicleSelection { SelectedAt = host.Now }), (load.AssumedVehicle, load.VehicleSelection));
    }

    [Fact]
    public async Task WhenAGuestUsesTheChargerOfASingleCar_ThenTheCarIsNotAssumedUntilTheUnplug()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var storage = await StartAsync(host, CreateManager(host, CreateLoad("Small")));
        await host.AdvanceAsync(TimeSpan.FromHours(8));

        // Act
        await GetLoad(storage).SelectGuestAsync(CancellationToken.None);
        var during = GetLoad(storage).AssumedVehicle;
        await GetLoad(storage).SelectVehicleAsync("Small", CancellationToken.None);
        var corrected = GetLoad(storage).AssumedVehicle;
        await GetLoad(storage).SelectGuestAsync(CancellationToken.None);
        await host.AdvanceAsync(TimeSpan.FromHours(12));

        // Assert
        Assert.Equal((null, "Small", "Small"), (during, corrected, GetLoad(storage).AssumedVehicle));
    }

    [Fact]
    public async Task WhenThereIsNothingToPick_ThenItThrows()
    {
        // Arrange
        var (none, several) = (CreateLoad(), CreateLoad("Small", "Large"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => none.SelectVehicleAsync("Small", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => none.SelectGuestAsync(CancellationToken.None));
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => several.SelectVehicleAsync("Other", CancellationToken.None));
        Assert.StartsWith("There is no car 'Other'. The cars are 'Small', 'Large'.", exception.Message);
        Assert.Null(several.VehicleSelection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheChoiceIsNotSaved_ThenItThrowsAndHoldsUntilARestart(bool hasStorage)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = CreateLoad("Small", "Large");
        var manager = CreateManager(host, load);
        host.Add("Manager", hasStorage ? new TestStorage(host.CreateSerializer()) { Manager = manager, IsDisconnected = true } : manager);

        // Act & Assert
        foreach (var select in new[] { load.SelectGuestAsync, (CancellationToken token) => load.SelectVehicleAsync("Large", token) })
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => select(CancellationToken.None));
            Assert.Equal("The choice could not be saved. It holds, but is lost with a restart.", exception.Message);
        }

        Assert.Equal("Large", load.AssumedVehicle);
    }

    [Theory]
    [InlineData(-2.5, true)] // the unplugging is recorded 2.5 min after the choice, within the reporting delay of 3 min
    [InlineData(-3.5, false)]
    public async Task WhenTheUnpluggingIsReportedAfterTheChoice_ThenTheChoiceIsForTheNextCar(double minutes, bool isKept)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var storage = await StartAsync(host, CreateManager(host, CreateLoad("Small", "Large")));
        await host.AdvanceAsync(TimeSpan.FromHours(19) + TimeSpan.FromMinutes(minutes));

        // Act
        await GetLoad(storage).SelectVehicleAsync("Large", CancellationToken.None);
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal(isKept ? "Large" : null, GetLoad(storage).AssumedVehicle);
    }

    [Fact]
    public async Task WhenACarIsPicked_ThenItHoldsAfterARestartUntilTheUnplug()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var storage = await StartAsync(host, CreateManager(host, CreateLoad("Small", "Large")));
        await host.AdvanceAsync(TimeSpan.FromHours(8));

        // Act
        await GetLoad(storage).SelectVehicleAsync("Large", CancellationToken.None);
        await host.DisposeAsync();
        storage = await StartAsync(host, (EnergyManager)host.CreateSerializer().Deserialize(storage.File!)!);
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert: one hour before the unplug.
        Assert.Equal("Large", GetLoad(storage).AssumedVehicle);

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(1.2));

        // Assert: also in the file.
        Assert.Null(GetLoad(storage).VehicleSelection);
        Assert.DoesNotContain("vehicleSelection", storage.File);
    }

    [Fact]
    public async Task WhenTheCarWasUnpluggedDuringARestart_ThenTheChoiceEnds()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var storage = await StartAsync(host, CreateManager(host, CreateLoad("Small", "Large")));
        await host.AdvanceAsync(TimeSpan.FromHours(8));
        await GetLoad(storage).SelectGuestAsync(CancellationToken.None);
        await host.DisposeAsync();

        // Act: the next car is already plugged in.
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromHours(24));
        storage = await StartAsync(host, (EnergyManager)host.CreateSerializer().Deserialize(storage.File!)!);

        // Assert
        Assert.Null(GetLoad(storage).VehicleSelection);
    }

    [Fact]
    public async Task WhenACarIsPickedBeforeThePlugIn_ThenItHoldsForTheNextSession()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var storage = await StartAsync(host, CreateManager(host, CreateLoad("Small", "Large")));

        // Act
        await GetLoad(storage).SelectVehicleAsync("Small", CancellationToken.None);
        await host.AdvanceAsync(TimeSpan.FromHours(18));

        // Assert
        Assert.Equal("Small", GetLoad(storage).AssumedVehicle);
    }

    [Fact]
    public async Task WhenTheConfigurationIsSavedWithAnOlderChoice_ThenTheNewerOneStays()
    {
        // Arrange: an editor holds the configuration from before.
        await using var host = new EnergyTestHost();
        var manager = CreateManager(host, CreateLoad("Small", "Large"));
        host.Add("Storage", new TestStorage(host.CreateSerializer()) { Manager = manager });
        var older = new VehicleSelection { Name = "Small", SelectedAt = host.Now.AddMinutes(-1) };
        await ((ChargerLoad)manager.Loads["Car"]).SelectVehicleAsync("Large", CancellationToken.None);

        foreach (var selection in new[] { null, older })
        {
            // Act
            var edited = CreateLoad("Small", "Large");
            edited.VehicleSelection = selection;
            manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = edited };

            // Assert
            Assert.Equal("Large", edited.AssumedVehicle);
        }
    }

    [Fact]
    public async Task WhenTheEndOfAChoiceCannotBeSaved_ThenTheStatusShowsItAndTheManagerGoesOn()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var storage = await StartAsync(host, CreateManager(host, CreateLoad("Small", "Large")));
        await GetLoad(storage).SelectVehicleAsync("Small", CancellationToken.None);
        storage.IsFailing = true;

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(20));
        var (status, message) = (storage.Manager!.Status, storage.Manager.StatusMessage);
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal((ServiceStatus.Error, "The disk is full."), (status, message));
        Assert.Equal((ServiceStatus.Running, null), (storage.Manager.Status, GetLoad(storage).VehicleSelection));
    }

    private static async Task<TestStorage> StartAsync(EnergyTestHost host, EnergyManager manager)
    {
        host.Add("Small", new TestVehicle());
        host.Add("Large", new TestVehicle());
        var storage = new TestStorage(host.CreateSerializer()) { Manager = manager };
        host.Add("Storage", storage);
        await host.RunUpdateAsync(() => host.StartWithoutWaitingAsync(manager));
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        return storage;
    }

    private static EnergyManager CreateManager(EnergyTestHost host, ChargerLoad load)
    {
        var manager = host.CreateManager();
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = load };
        return manager;
    }

    private static ChargerLoad CreateLoad(params string[] vehicles) => new()
    {
        ChargerPath = "/Charger",
        Vehicles = vehicles.ToDictionary(name => name, name => new VehicleConfiguration { VehiclePath = $"/{name}", Capacity = 60m })
    };

    private static ChargerLoad GetLoad(TestStorage storage) => (ChargerLoad)storage.Manager!.Loads["Car"];
}
