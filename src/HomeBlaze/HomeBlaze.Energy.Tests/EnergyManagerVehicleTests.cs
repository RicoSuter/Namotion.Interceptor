using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Tests.Testing.Graph;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests;

/// <summary>
/// An energy manager that knows the charge level of the car. The car is plugged in from 07:00 to 19:00 of every day and charges 11.04 kWh at once, and the
/// sun shines from 10:00 to 16:00.
/// </summary>
public class EnergyManagerVehicleTests
{
    [Fact]
    public async Task WhenACarIsConfigured_ThenTheStateShowsItsLevels()
    {
        // Arrange: 10 % on the first day, nothing on the second one.
        await using var host = new EnergyTestHost();
        host.Add("Vehicle", new TestVehicle());
        host.House.Record("/Vehicle/BatteryLevel", host.Now.AddDays(-2).AddHours(6), 0.1m);
        var manager = CreateManager(host);

        // Act
        await host.StartAsync(manager);

        // Assert: the 11.04 kWh are 16.56 points, so the car leaves with 26.56 %.
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.Equal((0.5m, 1), (manager.Comparison!.KnownLevelShare, manager.Comparison.Sessions.Count(session => session.IsBelowMinimumLevel)));
        var sessions = manager.Comparison.Sessions;
        Assert.Equal((0.2656m, 0.2656m, 0.2656m), (sessions[0].Real.Level, sessions[0].WithoutManager.Level, sessions[0].WithManager.Level));
        Assert.Equal(sessions[0].PluggedInAt, sessions[0].WithManager.StartedAt);
        Assert.Equal(sessions[1].PluggedInAt.AddHours(3).AddMinutes(5.5), sessions[1].WithManager.StartedAt);
    }

    [Fact]
    public async Task WhenNoCarIsConfigured_ThenTheStateHasNoLevels()
    {
        // Arrange
        await using var host = new EnergyTestHost();

        // Act
        var manager = await host.StartAsync();

        // Assert
        Assert.Null(manager.Comparison!.KnownLevelShare);
        Assert.All(manager.Comparison.Sessions, session => Assert.Null(session.Vehicle));
    }

    [Fact]
    public async Task WhenACarIsConfigured_ThenAnUpdateOnlyAddsTheNewTimeAndGivesTheResultOfASingleRun()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.Add("Vehicle", new TestVehicle());
        for (var day = -2; day < 2; day++)
        {
            host.House.Record("/Vehicle/BatteryLevel", host.Now.AddDays(day).AddHours(6), 0.1m - day * 0.02m);
        }

        var manager = await host.StartAsync(CreateManager(host));
        var queryCount = host.History.QueryCount;

        // Act
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));
        var newQueryCount = host.History.QueryCount - queryCount;
        await host.AdvanceAsync(TimeSpan.FromHours(9));

        // Assert: one read of the grid, the production, the plug, the power, the phases, the control, the mode and the first mode. The last car is still plugged in.
        Assert.Equal(8, newQueryCount);
        Assert.Equal(1m, manager.Comparison!.KnownLevelShare);
        Assert.Equal(Describe(await host.SimulateAsync(manager, manager.SimulatedUntil!.Value)), Describe(manager.Comparison));
    }

    [Fact]
    public async Task WhenTheCarIsNotLoadedYet_ThenTheManagerWaitsForIt()
    {
        // Arrange
        await using var host = new EnergyTestHost();

        // Act
        var manager = await host.StartAsync(CreateManager(host));

        // Assert
        Assert.Equal((ServiceStatus.Starting, "Waiting for '/Vehicle'."), (manager.Status, manager.StatusMessage));
    }

    [Fact]
    public async Task WhenTheCarIsFoundBeforeTheHistoryKnowsIt_ThenTheManagerWaitsForRecordedValues()
    {
        // Arrange: while a device is added, its properties can already be found, but not yet what is recorded of them.
        await using var host = new EnergyTestHost();
        host.Attributes.IsHolding = true;
        host.Add("Vehicle", new TestVehicle());
        var manager = CreateManager(host);

        // Act
        await host.StartAsync(manager);
        var first = (manager.Status, manager.StatusMessage);
        host.Attributes.Release();
        await host.AdvanceAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal((ServiceStatus.Starting, "Waiting for recorded values."), first);
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
    }

    private static EnergyManager CreateManager(EnergyTestHost host)
    {
        var manager = host.CreateManager();
        ((ChargerLoad)manager.Loads["Car"]).Vehicles =
            new Dictionary<string, VehicleConfiguration> { ["Car"] = new() { VehiclePath = "/Vehicle", Capacity = 60m } };
        return manager;
    }
}
