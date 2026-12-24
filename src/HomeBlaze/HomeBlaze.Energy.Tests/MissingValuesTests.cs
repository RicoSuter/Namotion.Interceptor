using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Tests.Testing.Graph;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests;

/// <summary>
/// Values that history does not have must show in the status, because the results of the rest look the same.
/// </summary>
public class MissingValuesTests
{
    private const string Advice = " of the simulated time. Check whether the devices are online and history records these values.";

    [Fact]
    public async Task WhenAValueIsMissingForAPartOfTheTime_ThenTheStatusNamesItsShare()
    {
        // Arrange: from 16:00 to 07:00 of two days.
        await using var host = new EnergyTestHost();
        host.House.Record("/Grid/Power", host.Now.AddDays(-2).AddHours(16), null);

        // Act
        var manager = await host.StartAsync();

        // Assert
        Assert.Equal(
            (ServiceStatus.Running, "Recorded values are missing, so the results are less reliable: Grid meter 1 ('/Grid/Power') 31 %" + Advice),
            (manager.Status, manager.StatusMessage));
        Assert.Equal(0.687m, decimal.Round(manager.CoveredShare!.Value, 3));
        Assert.NotNull(manager.Saving);
    }

    [Fact]
    public async Task WhenAValueIsMissingForAShortTime_ThenTheStatusStaysQuiet()
    {
        // Arrange: from 06:00 to 07:00, 2 % of two days.
        await using var host = new EnergyTestHost();
        host.House.Record("/Inverter/Power", host.Now.AddDays(-1).AddHours(6), null);

        // Act
        var manager = await host.StartAsync();

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.Equal(0.979m, decimal.Round(manager.CoveredShare!.Value, 3));
    }

    [Theory]
    [InlineData(1 / 60d, null)]
    [InlineData(10, "Recorded values are missing, so the results are less reliable: Battery 1 ('/Inverter/BatteryLevel') 21 %" + Advice)]
    public async Task WhenABatteryReportsAWrongLevelForAWhile_ThenTheManagerGoesOnAndNamesItWhenItIsLong(double hours, string? message)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var glitch = host.Now.AddDays(-2).AddHours(2);
        host.House
            .Record("/Inverter/BatteryPower", host.Now.AddDays(-10), 0m)
            .Record("/Inverter/BatteryLevel", host.Now.AddDays(-10), 0.5m)
            .Record("/Inverter/BatteryLevel", glitch, 655.35m)
            .Record("/Inverter/BatteryLevel", glitch.AddHours(hours), 0.5m);
        var manager = CreateManagerWithBattery(host);

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.Equal((ServiceStatus.Running, message), (manager.Status, manager.StatusMessage));
        Assert.Equal(1d - hours / 48d, (double)manager.CoveredShare!.Value, 0.0005d);
        Assert.NotNull(manager.Saving);
    }

    [Fact]
    public async Task WhenARunningManagerGetsWrongLevels_ThenItNeverStops()
    {
        // Arrange: a battery that reports wrong levels for 20 min from now on, longer than what an update reads.
        await using var host = new EnergyTestHost();
        host.House
            .Record("/Inverter/BatteryPower", host.Now.AddDays(-10), 0m)
            .Record("/Inverter/BatteryLevel", host.Now.AddDays(-10), 0.5m)
            .Record("/Inverter/BatteryLevel", host.Now, 655.35m)
            .Record("/Inverter/BatteryLevel", host.Now.AddMinutes(20), 0.5m);
        var manager = await host.StartAsync(CreateManagerWithBattery(host));

        // Act
        var statuses = new List<ServiceStatus>();
        for (var minute = 0; minute < 60; minute++)
        {
            await host.AdvanceAsync(TimeSpan.FromMinutes(1));
            statuses.Add(manager.Status);
        }

        // Assert
        Assert.All(statuses, status => Assert.Equal(ServiceStatus.Running, status));
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.Equal(host.Now.AddMinutes(-3.5), manager.SimulatedUntil);
        Assert.Equal(Describe(await host.SimulateAsync(manager, manager.SimulatedUntil!.Value)), Describe(manager.Comparison));
    }

    [Fact]
    public async Task WhenABatteryStartsWithWrongLevelsAtTheEndOfAPiece_ThenTheManagerDoesNotStop()
    {
        // Arrange: the first piece ends after 23 h and has only wrong levels, for its last 10 min.
        await using var host = new EnergyTestHost();
        var firstLevel = host.Now.AddDays(-2).AddHours(23).AddMinutes(-10);
        host.House
            .Record("/Inverter/BatteryPower", firstLevel, 0m)
            .Record("/Inverter/BatteryLevel", firstLevel, 655.35m)
            .Record("/Inverter/BatteryLevel", firstLevel.AddMinutes(15), 0.5m);

        // Act
        var manager = await host.StartAsync(CreateManagerWithBattery(host));

        // Assert
        Assert.Equal(ServiceStatus.Running, manager.Status);
        Assert.StartsWith("Recorded values are missing", manager.StatusMessage);
        Assert.Equal(host.Now.AddMinutes(-3.5), manager.SimulatedUntil);
        Assert.NotNull(manager.Saving);
    }

    [Fact]
    public async Task WhenAValueWasNeverRecorded_ThenThereAreNoResults()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.Site.ProductionMeters = [.. manager.Site.ProductionMeters, new() { Path = "/Grid/BatteryPower" }];

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.Equal(
            (ServiceStatus.Running, "No results, because not all values were ever recorded at the same time. Missing: Production meter 2 ('/Grid/BatteryPower') 100 %" + Advice),
            (manager.Status, manager.StatusMessage));
        Assert.Equal((0m, 0m, host.Now.AddDays(-2)), (manager.CoveredShare, manager.CoveredDays, manager.SimulatedFrom));
        AssertNoResults(manager);
    }

    [Fact]
    public async Task WhenAllValuesGoMissing_ThenTheOldResultsAreGone()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();

        // Act
        manager.Site.GridMeters[0].Path = "/Grid/BatteryPower";
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.StartsWith("No results, because", manager.StatusMessage);
        AssertNoResults(manager);
    }

    [Fact]
    public async Task WhenThePlugStateOfAChargerWasNeverRecorded_ThenTheStatusSaysSo()
    {
        // Arrange: without it, the power of the charger would count as the one of the house.
        await using var host = new EnergyTestHost();
        host.Add("Second", new TestCharger());
        var manager = host.CreateManager();
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(manager.Loads) { ["Second"] = new ChargerLoad { ChargerPath = "/Second" } };

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.Equal(
            (ServiceStatus.Running, "Recorded values are missing, so the results are less reliable: Load 'Second' ('/Second/IsPluggedIn') 100 %" + Advice),
            (manager.Status, manager.StatusMessage));
    }

    [Fact]
    public async Task WhenTheStartMovesToTheFuture_ThenTheOldResultsAreGoneUntilItMovesBack()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();
        var (start, saving) = (manager.SimulationStart, manager.Saving);

        // Act
        manager.SimulationStart = new DateOnly(2026, 6, 17);
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Equal((ServiceStatus.Running, "No results yet. The simulation starts on Wed 17 Jun 2026."), (manager.Status, manager.StatusMessage));
        Assert.Equal((null, null, null), (manager.SimulatedFrom, manager.SimulatedUntil, manager.CoveredDays));
        AssertNoResults(manager);

        // Act
        manager.SimulationStart = start;
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Equal((null, saving), (manager.StatusMessage, manager.Saving));
        Assert.NotNull(manager.Loads["Car"].SimulatedPower);
    }

    [Fact]
    public async Task WhenTheStartIsLongBeforeTheRecording_ThenTheSimulationStartsWithTheRecording()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.SimulationStart = new DateOnly(1, 1, 1);

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.Equal((ServiceStatus.Running, null, 1m), (manager.Status, manager.StatusMessage, manager.CoveredShare));
        Assert.Equal(host.Now.AddDays(-10).AddHours(-1), manager.SimulatedFrom);
        Assert.Equal(10, manager.Comparison!.Days.Count(day => day.Date >= new DateOnly(2026, 6, 5)));
    }

    private static EnergyManager CreateManagerWithBattery(EnergyTestHost host)
    {
        var manager = host.CreateManager();
        manager.Site.Batteries =
        [
            new()
            {
                LevelPath = "/Inverter/BatteryLevel",
                PowerPath = "/Inverter/BatteryPower",
                Capacity = 10m,
                MaximumChargePower = 5000m,
                MaximumDischargePower = 5000m
            }
        ];
        return manager;
    }

    private static void AssertNoResults(EnergyManager manager)
    {
        Assert.Null(manager.Comparison);
        Assert.Null(manager.Saving);
        Assert.All(manager.Loads.Values, load => Assert.Equal((null, null, null), (load.SimulatedPower, load.SimulatedReason, load.SimulatedReasonUntil)));
    }
}
