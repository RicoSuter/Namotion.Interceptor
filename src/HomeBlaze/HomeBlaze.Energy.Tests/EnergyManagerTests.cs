using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.History.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests;

public class EnergyManagerTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Theory]
    [InlineData(null, EnergyManager.DefaultTitle)]
    [InlineData(" ", EnergyManager.DefaultTitle)]
    [InlineData("Copy", "Copy")]
    public async Task WhenAManagerHasNoTitle_ThenItHasTheSameNameEverywhere(string? title, string expected)
    {
        // Arrange
        await using var host = new EnergyTestHost(recordedDays: 0);
        var manager = host.CreateManager();

        // Act
        manager.Title = title;

        // Assert
        Assert.Equal(expected, manager.GetTitle());
    }

    [Fact]
    public async Task WhenDaysAreRecorded_ThenTheResultsArePublished()
    {
        // Arrange
        await using var host = new EnergyTestHost();

        // Act
        var manager = await host.StartAsync();

        // Assert: with the manager the 11.04 kWh come from the sun, apart from the slow start, and are worth 0.20 per kWh on both days.
        var until = host.Now - TimeSpan.FromMinutes(3.5);
        Assert.Equal((ServiceStatus.Running, null, 1m), (manager.Status, manager.StatusMessage, manager.Progress));
        Assert.Equal((host.Now.AddDays(-2), until), (manager.SimulatedFrom, manager.SimulatedUntil));
        Assert.InRange(manager.Saving!.Value, 4.3m, 4.416m);
        Assert.Equal((2m, 1m, false), (decimal.Round(manager.CoveredDays!.Value, 2), manager.CoveredShare, manager.Comparison!.IsPreliminary));
        Assert.Equal(new ModelDeviation(0m, 0m, 0m), ModelDeviation.Create(manager.Comparison));
        Assert.Equal((0m, 0m, 0m), (manager.Comparison.NegativeConsumption, manager.Comparison.NegativePvEnergy, manager.Comparison.MissingEnergy));
        Assert.Equal(Describe(await host.SimulateAsync(manager, until)), Describe(manager.Comparison));
    }

    [Fact]
    public async Task WhenResultsArePublished_ThenTheyAreThoseOfTheComparison()
    {
        // Arrange
        await using var host = new EnergyTestHost();

        // Act
        var manager = await host.StartAsync();

        // Assert
        var comparison = manager.Comparison!;
        Assert.Equal(comparison.Saving, manager.Saving!.Value, 4);
    }

    [Fact]
    public async Task WhenTimeAdvances_ThenTheSimulationFollows()
    {
        // Arrange: 09:50, so the car waits for the sun.
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();
        await host.AdvanceAsync(TimeSpan.FromMinutes(9 * 60 + 50));
        var load = manager.Loads["Car"];
        Assert.Equal((0m, LoadReasonKind.WaitingForSurplus), (load.SimulatedPower, load.SimulatedReason));
        Assert.True(manager.Comparison!.IsPreliminary);

        // Act
        var reasons = new List<(LoadReasonKind?, bool HasEnd)>();
        for (var minute = 0; minute < 30; minute++)
        {
            await host.AdvanceAsync(Minute);
            reasons.Add((load.SimulatedReason, load.SimulatedReasonUntil is not null));
        }

        // Assert: 8000 W minus 500 W for the house and 100 W residual power leave 10 A.
        Assert.Contains((LoadReasonKind.StartingSoon, true), reasons);
        Assert.Equal((LoadReasonKind.OnSurplus, false), reasons[^1]);
        Assert.Equal(6900m, load.SimulatedPower);
        Assert.Equal(host.Now - TimeSpan.FromMinutes(3.5), manager.SimulatedUntil);
        Assert.Equal(Describe(await host.SimulateAsync(manager, manager.SimulatedUntil!.Value)), Describe(manager.Comparison));
    }

    [Fact]
    public async Task WhenTheConfigurationChanges_ThenTheWholeTimeIsSimulatedAgain()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();
        var saving = manager.Saving;

        // Act
        manager.Tariff.ImportPrice = 0.5m;
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.InRange(manager.Saving!.Value, saving!.Value * 1.9m, saving.Value * 2.1m);
    }

    [Fact]
    public async Task WhenTheConfigurationChangesWhileComputing_ThenOnlyTheNewOneHasResults()
    {
        // Arrange: ten days are 11 pieces of 23 hours with 6 queries each, after one for the first mode, and the change comes in the second one.
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager(days: 10);
        host.Add(EnergyTestHost.ManagerName, manager);
        host.History.BeforeQuery = (number, _) =>
        {
            if (number != 9)
            {
                return Task.CompletedTask;
            }

            Assert.Null(manager.Saving);
            Assert.InRange(manager.Progress!.Value, 0.09m, 0.1m);
            Assert.Equal((ServiceStatus.Running, "Simulating the recorded days."), (manager.Status, manager.StatusMessage));
            manager.Loads["Car"].Mode = FlexibleLoadMode.Normal;
            return manager.ApplyConfigurationAsync(CancellationToken.None);
        };

        // Act
        await host.RunUpdateAsync(() => host.StartWithoutWaitingAsync(manager));

        // Assert: 2 pieces with the old configuration and all with the new one.
        Assert.Null(manager.StatusMessage);
        Assert.Equal((0m, 1m), (manager.Saving, manager.Progress));
        Assert.Equal(13 * 6 + 2, host.History.QueryCount);
    }

    [Fact]
    public async Task WhenACarStaysPluggedInForDays_ThenTheResultsAreThoseOfOneRun()
    {
        // Arrange: the car of the second day is never unplugged.
        var now = new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);
        await using var host = new EnergyTestHost(now);
        for (var day = -8; day < 0; day++)
        {
            host.House.RecordPluggedIn("/Charger/IsPluggedIn", now.AddDays(day).AddHours(19), true);
        }

        // Act
        var manager = await host.StartAsync(host.CreateManager(days: 10));
        var first = Describe(manager.Comparison);
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert: the recording has another car at the next plug in, but this is the same session.
        Assert.Equal(Describe(await host.SimulateAsync(manager, host.Now.AddMinutes(-4.5))), first);
        Assert.Equal(Describe(await host.SimulateAsync(manager, host.Now.AddMinutes(-3.5))), Describe(manager.Comparison));
        Assert.True(manager.Comparison!.IsPreliminary);
    }

    [Fact]
    public async Task WhenTheSameConfigurationIsApplied_ThenNothingIsReadAgain()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();
        var queryCount = host.History.QueryCount;

        // Act
        manager.Title = "Changed";
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert: only for the first mode, because none is recorded.
        Assert.Equal(queryCount + 1, host.History.QueryCount);
    }

    [Fact]
    public async Task WhenAnAutomationChangesTheMode_ThenTheNextUpdateSimulatesIt()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();

        // Act
        manager.Loads["Car"].Mode = FlexibleLoadMode.Normal;
        await host.AdvanceAsync(Minute);

        // Assert: the car charges at once, as without manager.
        Assert.Equal(0m, manager.Saving);
    }

    [Fact]
    public async Task WhenLoadsAreReplaced_ThenTheirStateStays()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();
        var replaced = manager.Loads["Car"];

        // Act
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = "/Charger" } };

        // Assert
        var load = manager.Loads["Car"];
        Assert.NotNull(load.SimulatedPower);
        Assert.Equal(
            (replaced.SimulatedPower, replaced.SimulatedReason, replaced.SimulatedReasonUntil),
            (load.SimulatedPower, load.SimulatedReason, load.SimulatedReasonUntil));
    }

    [Fact]
    public async Task WhenTheChargerReportsItsPhasesAndCurrent_ThenTheyCountInsteadOfTheDefaults()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.Loads["Car"] = new ChargerLoad { ChargerPath = "/Charger" };
        await host.StartAsync(manager);
        var saving = manager.Saving!.Value;

        // Act: with one phase and 10 A the car gets 2.3 kW for 6 h, so it is full after 4.8 h.
        (host.Charger.ChargingPhases, host.Charger.MaximumChargingCurrentLimit) = (1, 10m);
        await host.AdvanceAsync(Minute);
        var reported = manager.Comparison!.Sessions[0].WithManager;
        (host.Charger.ChargingPhases, host.Charger.MaximumChargingCurrentLimit) = (null, null);
        await host.AdvanceAsync(Minute);

        // Assert: what the charger reported stays when it is offline.
        Assert.InRange((reported.EndedAt - reported.StartedAt)!.Value.TotalHours, 4.7, 4.9);
        Assert.Equal(Describe(reported), Describe(manager.Comparison.Sessions[0].WithManager));
        Assert.NotEqual(saving, manager.Saving.Value);
    }

    [Fact]
    public async Task WhenAPathAppearsLater_ThenTheSimulationStarts()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.Site.GridMeters[0].Path = "/Late/Power";
        await host.StartAsync(manager);
        Assert.Equal((ServiceStatus.Starting, "Waiting for '/Late/Power'."), (manager.Status, manager.StatusMessage));

        // Act: the new device has no history yet.
        host.Add("Late", new TestMeter());
        await host.AdvanceAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal((ServiceStatus.Running, "No results, because not all values were ever recorded at the same time. Missing: Grid meter 1 ('/Late/Power') 100 %"
            + " of the simulated time. Check whether the devices are online and history records these values."), (manager.Status, manager.StatusMessage));
        Assert.Equal((0m, 0m), (manager.CoveredShare, manager.CoveredDays));
    }

    [Theory]
    [InlineData("/Other/Power")]
    [InlineData("/Other")]
    public async Task WhenADeviceIsFoundBeforeTheHistoryKnowsIt_ThenTheManagerWaitsForRecordedValues(string path)
    {
        // Arrange: while a device is added, its properties can already be found, but not yet what is recorded of them.
        await using var host = new EnergyTestHost();
        host.Attributes.IsHolding = true;
        host.Add("Other", path == "/Other" ? new TestCharger() : new TestMeter());
        var manager = host.CreateManager();
        if (path == "/Other")
        {
            manager.Loads["Car"] = new ChargerLoad { ChargerPath = path };
        }
        else
        {
            manager.Site.GridMeters[0].Path = path;
        }

        // Act
        await host.StartAsync(manager);
        var first = (manager.Status, manager.StatusMessage);
        host.Attributes.Release();
        await host.AdvanceAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal((ServiceStatus.Starting, "Waiting for recorded values."), first);
        Assert.Equal(ServiceStatus.Running, manager.Status);
    }

    [Fact]
    public async Task WhenTheHistoryNeverKnowsADevice_ThenItIsAnErrorAfterTheWaitingTime()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.Attributes.IsHolding = true;
        host.Add("Other", new TestMeter());
        var manager = host.CreateManager();
        manager.Site.GridMeters[0].Path = "/Other/Power";
        await host.StartAsync(manager);

        // Act
        await host.AdvanceAsync(TimeSpan.FromMinutes(5));

        // Assert
        Assert.Equal(ServiceStatus.Error, manager.Status);
        Assert.StartsWith("Grid meter 1: Path '/Other/Power' leads to Power, which history does not record.", manager.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAPathStaysAway_ThenItIsAnErrorThatIsStillRetried()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.Loads["Car"] = new ChargerLoad { ChargerPath = "/Garage/Charger" };
        manager.Site.GridMeters[0].Path = "/Grid/Powr";
        await host.StartAsync(manager);

        // Act
        await host.AdvanceAsync(TimeSpan.FromMinutes(5));

        // Assert
        const string message = "Grid meter 1: Path '/Grid/Powr' leads to no property. Load 'Car': ChargerPath '/Garage/Charger' leads to no vehicle charger. "
            + "Correct the path, or check why the device is not loaded.";
        Assert.Equal((ServiceStatus.Error, message), (manager.Status, manager.StatusMessage));
        manager.Site.GridMeters[0].Path = "/Grid/Power";
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = "/Charger" } };
        await host.AdvanceAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.NotNull(manager.Saving);
    }

    [Fact]
    public async Task WhenTheHistoryFails_ThenItIsRetriedAfterAMinute()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.History.IsFailing = true;

        // Act
        var manager = await host.StartAsync();
        await host.AdvanceAsync(Minute);
        var (status, message) = (manager.Status, manager.StatusMessage);
        host.History.IsFailing = false;
        await host.AdvanceAsync(Minute);

        // Assert: the same error is logged only once.
        Assert.Equal((ServiceStatus.Error, "The disk is gone."), (status, message));
        Assert.Single(host.Logger.Messages, entry => entry.Level == LogLevel.Error);
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.Equal(Describe(await host.SimulateAsync(manager, manager.SimulatedUntil!.Value)), Describe(manager.Comparison));
    }

    [Fact]
    public async Task WhenTheHistoryOpensLater_ThenTheWholeTimeIsSimulatedWithIt()
    {
        // Arrange: another store records the present already, as the one in memory after a start.
        await using var host = new EnergyTestHost();
        host.History.IsOpen = false;
        var manager = await host.StartAsync();
        Assert.Equal((ServiceStatus.Starting, "Waiting for recorded values."), (manager.Status, manager.StatusMessage));
        var present = new Testing.RecordedHouse(host.Now.AddHours(-1), host.Now.AddMinutes(1));
        host.Add("Present", new TestHistory(present.Store));
        await host.AdvanceAsync(Minute);
        var (status, message, share) = (manager.Status, manager.StatusMessage, manager.CoveredShare);
        present.Now = host.Now + Minute;
        await host.AdvanceAsync(Minute);
        Assert.Equal((ServiceStatus.Starting, "Waiting for recorded values.", null), (status, message, share));
        Assert.Equal(0m, manager.CoveredShare);

        // Act
        host.History.IsOpen = true;
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.InRange(manager.CoveredShare!.Value, 0.99m, 1m);
        Assert.Equal(host.Now.AddDays(-2), manager.SimulatedFrom!.Value.AddMinutes(3));
    }

    [Fact]
    public async Task WhenAStoreOpensAfterTheStart_ThenItsTimeIsInTheFirstResults()
    {
        // Arrange: without it, the one that has recorded for an hour would give a result at once.
        await using var host = new EnergyTestHost();
        var present = new TestHistory(host.House.Store) { Limit = new HistoryCoverage(host.Now.AddHours(-1), DateTimeOffset.MaxValue) };
        host.Add("Present", present);
        host.History.IsOpen = false;
        var manager = await host.StartAsync();
        var (status, message, results) = (manager.Status, manager.StatusMessage, manager.Comparison);

        // Act
        host.History.IsOpen = true;
        await host.AdvanceAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal((ServiceStatus.Starting, "Waiting for recorded values.", null), (status, message, results));
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.InRange(manager.CoveredDays!.Value, 1.9m, 2m);
    }

    [Fact]
    public async Task WhenAStoreNeverOpens_ThenTheOthersGiveResultsAfterTwoMinutes()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.Add("Closed", new TestHistory(host.House.Store) { IsOpen = false });

        // Act
        var manager = await host.StartAsync();
        var atFirst = manager.Comparison;
        await host.AdvanceAsync(2 * Minute);

        // Assert
        Assert.Null(atFirst);
        Assert.NotNull(manager.Comparison);
    }

    [Fact]
    public async Task WhenAStoreDoesNotRecord_ThenNobodyWaitsForIt()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.Add("Disabled", new TestHistory(host.House.Store) { IsOpen = false, IsRecording = false });

        // Act
        var manager = await host.StartAsync();

        // Assert
        Assert.NotNull(manager.Comparison);
    }

    [Fact]
    public async Task WhenAStoreIsAddedAfterTheFirstResults_ThenTheyStayUntilItHasOpened()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();

        // Act
        host.Add("Closed", new TestHistory(host.House.Store) { IsOpen = false });
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.NotNull(manager.Comparison);
    }

    [Fact]
    public async Task WhenTheStartIsInTheFuture_ThenTheManagerWaits()
    {
        // Arrange
        await using var host = new EnergyTestHost();

        // Act
        var manager = await host.StartAsync(host.CreateManager(days: -2));

        // Assert
        Assert.Equal((ServiceStatus.Running, "No results yet. The simulation starts on Wed 17 Jun 2026."), (manager.Status, manager.StatusMessage));
        Assert.Null(manager.Saving);
    }

    [Fact]
    public async Task WhenNoStartIsConfigured_ThenTheLastThirtyLocalDaysAreSimulated()
    {
        // Arrange: 01:59 in this time zone.
        await using var host = new EnergyTestHost(new DateTimeOffset(2026, 6, 14, 23, 59, 0, TimeSpan.Zero), recordedDays: 31);
        host.Time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"));
        var manager = host.CreateManager();
        manager.SimulationStart = null;

        // Act
        await host.StartAsync(manager);
        var first = manager.SimulatedFrom;
        await host.AdvanceAsync(TimeSpan.FromHours(22));
        var second = manager.SimulatedFrom;
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 5, 15, 22, 0, 0, TimeSpan.Zero), first);
        Assert.Equal((first, first!.Value.AddDays(1)), (second, manager.SimulatedFrom));
    }

    [Fact]
    public async Task WhenTheManagerStopsWhileComputing_ThenItEndsAtOnce()
    {
        // Arrange: the history answers the first piece and then nothing anymore.
        await using var host = new EnergyTestHost();
        host.History.BeforeQuery = (number, token) => number >= 5 ? Task.Delay(Timeout.Infinite, token) : Task.CompletedTask;
        var manager = host.CreateManager(days: 10);
        host.Add(EnergyTestHost.ManagerName, manager);
        await host.StartWithoutWaitingAsync(manager);
        await AsyncTestHelpers.WaitUntilAsync(() => host.History.QueryCount >= 5);

        // Act
        await ((IHostedService)manager).StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((ServiceStatus.Stopped, null), (manager.Status, manager.StatusMessage));
        Assert.Null(manager.Saving);
    }

    [Fact]
    public async Task WhenTwoManagersRun_ThenEachHasItsOwnResults()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var other = host.CreateManager();
        other.Loads["Car"].Mode = FlexibleLoadMode.Off;

        // Act
        var manager = await host.StartAsync();
        await host.StartAsync(other, "Other");

        // Assert: a car that never charges saves nothing.
        Assert.InRange(manager.Saving!.Value, 4.3m, 4.416m);
        Assert.InRange(other.Saving!.Value, -0.1m, 0.1m);
        Assert.Equal(22080m, other.Comparison!.MissingEnergy);
    }

    [Theory]
    [InlineData(null, "The energy manager Energy manager ")]
    [InlineData("Garage", "The energy manager Garage ")]
    public async Task WhenTheUpdateFails_ThenTheLogNamesTheManagerAlsoWithoutATitle(string? title, string expected)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.History.IsFailing = true;
        var manager = host.CreateManager();
        manager.Title = title;

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.StartsWith(expected, Assert.Single(host.Logger.Messages, entry => entry.Level == LogLevel.Error).Message, StringComparison.Ordinal);
    }
}
