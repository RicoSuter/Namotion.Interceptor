using HomeBlaze.Abstractions;
using HomeBlaze.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Samples.Tests.Testing;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Samples.Tests.Demo;

/// <summary>Runs the files of the demo that ship with the application.</summary>
public class EnergyDemoTests
{
    [Fact]
    public async Task WhenTheDemoStarts_ThenTheEnergyManagerShowsTheResultsOfTwoWeeks()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var (house, manager) = Load(host);

        // Act
        await host.StartAsync(house);
        await AsyncTestHelpers.WaitUntilAsync(() => house.SampleHistory is not null);
        await host.StartAsync(manager);
        await AsyncTestHelpers.WaitUntilAsync(() => manager is { Comparison: not null, Progress: 1m, StatusMessage: null });

        // Assert: the configuration fits the house, so the simulation without manager repeats what really happened.
        Assert.Equal((ServiceStatus.Running, null, ServiceStatus.Running, null), (house.Status, house.StatusMessage, manager.Status, manager.StatusMessage));
        Assert.InRange(manager.CoveredDays!.Value, 14.4m, 14.5m);
        var results = manager.Comparison!;
        Assert.Equal((0m, 0m), (results.NegativeConsumption, results.NegativePvEnergy));
        Assert.InRange(results.WithoutManager.Cost - results.Real.Cost, -0.1m, 0.1m);
        Assert.InRange(results.WithoutManager.ImportedEnergy - results.Real.ImportedEnergy, -500m, 500m);

        // The manager saves something, and more of the sun stays in the house.
        Assert.InRange(manager.Saving!.Value, 30m, 40m);
        Assert.True(results.WithManager.SelfConsumption > results.Real.SelfConsumption + 0.1m);

        // One day was dark, and on another one the car left before it was full.
        var days = results.Days.SkipLast(1).Where(day => day.CoveredShare == 1m).ToArray();
        Assert.Equal(14, days.Length);
        Assert.Single(days, day => day.WithManager.MissingEnergy >= 15_000m);
        Assert.Contains(days, day => day.WithManager.MissingEnergy is > 3_000m and < 10_000m);
        Assert.Contains(days, day => day.WithManager.MissingEnergy == 0m);
        Assert.DoesNotContain(days, day => day.Real.MissingEnergy > 0m);
    }

    [Fact]
    public async Task WhenTheOwnerAddsTheCarsOfTheDemo_ThenTheyChargeToTheirMinimumLevelFirst()
    {
        // Arrange: the small car comes home with 20 % and reports every minute, the family car with 89 % and only every 8 h.
        await using var host = new HouseTestHost();
        var (house, manager) = Load(host);
        AddCar("Left", 18m);
        AddCar("Right", 75m);

        // Act
        await host.StartAsync(house);
        await AsyncTestHelpers.WaitUntilAsync(() => house.SampleHistory is not null);
        await host.StartAsync(manager);
        await AsyncTestHelpers.WaitUntilAsync(() => manager is { Comparison: not null, Progress: 1m, StatusMessage: null });

        // Assert
        var left = manager.Comparison!.Sessions.Where(session => session is { LoadId: "Left", UnpluggedAt: not null }).ToArray();
        Assert.True(left.Length >= 13);
        Assert.All(left, session => Assert.Equal(0.2m, session.Vehicle!.LevelAtPlugIn!.Value, 2));
        Assert.All(left, session => Assert.InRange((session.WithManager.StartedAt - session.PluggedInAt)!.Value, TimeSpan.Zero, TimeSpan.FromMinutes(1)));
        var right = manager.Comparison.Sessions.Where(session => session is { LoadId: "Right", UnpluggedAt: not null }).Skip(1).ToArray();
        Assert.All(right, session => Assert.Equal(0.892m, session.Vehicle!.LevelAtPlugIn!.Value, 2));
        Assert.DoesNotContain(manager.Comparison.Sessions, session => session.IsBelowMinimumLevel);

        // At noon, the small car is plugged in.
        var status = ((ChargerLoad)manager.Loads["Left"]).VehicleStatus!;
        Assert.Equal(("Car", house.Chargers["Left"].Car.BatteryLevel), (status.Name, status.Level));
        Assert.Null(((ChargerLoad)manager.Loads["Right"]).VehicleStatus);

        void AddCar(string charger, decimal capacity) => ((ChargerLoad)manager.Loads[charger]).Vehicles =
            new Dictionary<string, VehicleConfiguration> { ["Car"] = new() { VehiclePath = $"/Demo/SimulatedHouse/Chargers[{charger}]/Car", Capacity = capacity } };
    }

    [Fact]
    public async Task WhenTheRecordingHasJustBegun_ThenTheResultsFollowThePresent()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var (house, manager) = Load(host);
        await host.RunUpdateAsync(() => host.StartAsync(house));
        await host.RunUpdateAsync(() => host.StartAsync(manager));
        var samplesUntil = house.SampleHistory!.Until;
        var firstUntil = manager.SimulatedUntil;

        // Act: the store that began first, where the samples end, only keeps the last minute. The other one began a moment later.
        var now = host.Now.AddMinutes(5);
        host.History.CoverageRanges = [new HistoryCoverage(samplesUntil.AddMilliseconds(200), now)];
        host.Time.Advance(now - host.Now);

        // Assert: the chargers report up to 3 min late, and a value needs up to 30 s to the stores.
        await AsyncTestHelpers.WaitUntilAsync(() => manager.SimulatedUntil != firstUntil);
        Assert.Equal(now.AddMinutes(-3.5), manager.SimulatedUntil);
    }

    [Fact]
    public async Task WhenTheDemoStarts_ThenTheManagerKnowsTheBatteryAndTheCableOfTheHouse()
    {
        // Arrange
        await using var host = new HouseTestHost();

        // Act
        var (house, manager) = Load(host);

        // Assert
        var battery = manager.Site.Batteries.Single();
        Assert.Equal((house.BatteryCapacity, house.MaximumBatteryPower, house.MaximumBatteryPower),
            (battery.Capacity, battery.MaximumChargePower, battery.MaximumDischargePower));
        Assert.Equal(house.SharedCableCurrent, manager.Circuits["Cable"].MaximumCurrent);
        Assert.Equal(house.Chargers.Keys.Order(), manager.Loads.Keys.Order());
    }

    private static (SimulatedHouse House, EnergyManager Manager) Load(HouseTestHost host)
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(host.Time)
            .AddSingleton(host.Resolver)
            .AddSingleton<IHostApplicationLifetime>(new ApplicationLifetime(NullLogger<ApplicationLifetime>.Instance))
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .BuildServiceProvider();
        var types = new TypeProvider().AddAssembly(typeof(SimulatedHouse).Assembly).AddAssembly(typeof(EnergyManager).Assembly);
        var serializer = new ConfigurableSubjectSerializer(types, services);
        var house = Assert.IsType<SimulatedHouse>(serializer.Deserialize(File.ReadAllText(GetPath("SimulatedHouse.json"))));
        var manager = Assert.IsType<EnergyManager>(serializer.Deserialize(File.ReadAllText(GetPath("EnergyManager.json"))));

        var folder = new TestRoot();
        host.Add("Demo", folder);
        folder.Children = new Dictionary<string, IInterceptorSubject> { ["SimulatedHouse"] = house, ["EnergyManager"] = manager };
        return (house, manager);
    }

    private static string GetPath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "Namotion.Interceptor.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(
            directory?.FullName ?? throw new InvalidOperationException("Repository root not found."),
            "src/HomeBlaze/HomeBlaze/Data/Files/Demo", fileName);
    }
}
