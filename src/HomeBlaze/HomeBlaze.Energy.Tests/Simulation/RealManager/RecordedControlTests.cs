using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results.RealManager;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests.Simulation.RealManager;

/// <summary>What the energy manager records about its control, and what its own simulation makes of it.</summary>
public sealed class RecordedControlTests : IDisposable
{
    private readonly TestDataDirectory _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public async Task WhenHistoryRecords_ThenItKnowsTheModeAndTheControlAlsoWithoutAChange()
    {
        // Arrange
        await using var host = CreateHost();
        using var recording = host.RecordChanges();
        var manager = await host.StartAsync();

        // Act
        await host.AdvanceAsync(TimeSpan.FromMinutes(2));

        // Assert
        Assert.Equal((false, FlexibleLoadMode.Optimize), (manager.IsControlling, manager.Loads["Car"].RecordedMode));
        Assert.Equal(0d, (await host.House.Store.GetLastNumericSampleBeforeAsync("/Energy/IsControlling", host.Now, CancellationToken.None))!.Number);

        // Act: an automation and a saved configuration.
        manager.Loads["Car"].Mode = FlexibleLoadMode.Off;
        Assert.Equal(FlexibleLoadMode.Off, manager.Loads["Car"].RecordedMode);
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = "/Charger", Mode = FlexibleLoadMode.Normal } };
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Equal(FlexibleLoadMode.Normal, manager.Loads["Car"].RecordedMode);
    }

    [Fact]
    public async Task WhenTheControlOfALoadStaysTheSameSinceTheStart_ThenHistoryKnowsItAnyway()
    {
        // Arrange: the control has begun before the store records.
        await using var host = CreateHost();
        host.History.Limit = new HistoryCoverage(DateTimeOffset.MinValue, host.Now.AddMinutes(-1));
        var manager = await host.StartAsync();
        manager.Loads["Car"].Control = LoadControlState.NotControlled;
        await host.AdvanceAsync(TimeSpan.FromMinutes(2));
        Assert.Null(manager.Loads["Car"].RecordedControl);

        // Act
        host.History.Limit = null;
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal(LoadControlState.NotControlled, manager.Loads["Car"].RecordedControl);

        // Act
        manager.Loads["Car"].Control = LoadControlState.Steering;

        // Assert
        Assert.Equal(LoadControlState.Steering, manager.Loads["Car"].RecordedControl);
        Assert.EndsWith("RecordedControl", host.CreateSetup(manager).Sources.Chargers.Single().Control!.StatePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenHistoryDoesNotRecordYet_ThenTheValuesWaitForIt()
    {
        // Arrange: the store still has only what it recorded before the restart of the host.
        await using var host = CreateHost();
        host.History.Limit = new HistoryCoverage(DateTimeOffset.MinValue, host.Now.AddMinutes(-1));
        var manager = await host.StartAsync();
        await host.AdvanceAsync(TimeSpan.FromMinutes(2));
        Assert.Equal(((bool?)null, (FlexibleLoadMode?)null), (manager.IsControlling, manager.Loads["Car"].RecordedMode));

        // Act
        host.History.Limit = null;
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal((false, FlexibleLoadMode.Optimize), (manager.IsControlling, manager.Loads["Car"].RecordedMode));
    }

    [Fact]
    public async Task WhenAnAutomationSwitchesALoadOffForAnHour_ThenTheResultsBeforeStayTheSame()
    {
        // Arrange: the manager runs for a day, and what it has simulated of the days before is the same for the rest of the test.
        await using var host = CreateHost();
        using var recording = host.RecordChanges();
        var manager = await host.StartAsync(host.CreateManager(days: 0));
        await RunAsync(host, TimeSpan.FromHours(11));
        await host.AdvanceAsync(TimeSpan.FromMinutes(4));
        var before = manager.Comparison!.Sessions.Single().WithManager;
        Assert.True(before.Energy.Total > 1000m);

        // Act
        manager.Loads["Car"].Mode = FlexibleLoadMode.Off;
        await RunAsync(host, TimeSpan.FromMinutes(30));

        // Assert: the simulation is there where the mode is Off, and only the time since then is without charging.
        Assert.Equal(LoadReasonKind.SwitchedOff, manager.Loads["Car"].SimulatedReason);
        var during = manager.Comparison.Sessions.Single().WithManager;
        Assert.Equal((before.StartedAt, host.Now.Date.AddHours(11).AddMinutes(4)), (during.StartedAt, during.EndedAt!.Value.UtcDateTime));
        Assert.True(during.Energy.Total >= before.Energy.Total);

        // Act
        manager.Loads["Car"].Mode = FlexibleLoadMode.Optimize;
        await RunAsync(host, TimeSpan.FromHours(2));

        // Assert: it has charged before and after it.
        Assert.True(manager.Comparison.Sessions.Single().WithManager.EndedAt > during.EndedAt.Value.AddMinutes(30));
        Assert.Equal(11040m, manager.Comparison.WithManager.Loads.Single().Energy.Total, 3);
    }

    [Fact]
    public async Task WhenTheManagerIsSwitchedOnAndOff_ThenItsResultsContainTheTime()
    {
        // Arrange
        await using var host = CreateHost();
        using var recording = host.RecordChanges();
        var (charger, grid) = (new SteerableCharger(host.Time), new TestMeter());
        host.Add("Charger", charger);
        host.Add("Grid", grid);
        var manager = await host.StartAsync(host.CreateManager(days: 1));
        await RunAsync(host, TimeSpan.FromMinutes(10));
        var switchedOnAt = host.Now;

        // Act
        manager.Mode = EnergyManagerMode.Active;
        manager.IsEnabled = true;
        await WaitUntilRecordedAsync(host, isControlling: true);
        await RunAsync(host, TimeSpan.FromMinutes(60), Poll);
        manager.IsEnabled = false;
        await WaitUntilRecordedAsync(host, isControlling: false);
        await RunAsync(host, TimeSpan.FromMinutes(10));

        // Assert
        var results = manager.Comparison!;
        Assert.Equal([new ActivePeriod(switchedOnAt, switchedOnAt.AddMinutes(60))], results.ActivePeriods.ToArray());
        var timeline = await host.House.ReadAsync(host.CreateSetup(manager).Sources, switchedOnAt, switchedOnAt.AddMinutes(30));
        Assert.Equal((0m, LoadReasonKind.WaitingForSurplus), (timeline.GetRequestedPower(0, 40), timeline.GetReason(0, 40)));

        // Act: a simulation that only knows the history.
        var other = await host.SimulateAsync(manager, manager.SimulatedUntil!.Value);

        // Assert
        Assert.Equal(Describe(other), Describe(results));

        void Poll()
        {
            charger.Poll();
            grid.Power = 500m + host.Now.Minute % 7 + charger.Situation.Power;
        }
    }

    [Fact]
    public async Task WhenTheFirstModeWasRecordedLater_ThenItCountsForTheTimeBefore()
    {
        // Arrange: recorded since yesterday noon. An automation has switched the load off just now.
        await using var host = CreateHost();
        var manager = host.CreateManager();
        host.Add(EnergyTestHost.ManagerName, manager);
        var before = Describe((await host.SimulateAsync(manager, host.Now.AddMinutes(-4))).WithManager);
        var path = host.CreateSetup(manager).Sources.Chargers.Single().Control!.ModePath!;
        host.House.RecordName<FlexibleLoadMode>(path, host.Now.AddHours(-12), FlexibleLoadMode.Optimize).RecordName<FlexibleLoadMode>(path, host.Now, FlexibleLoadMode.Off);
        manager.Loads["Car"].Mode = FlexibleLoadMode.Off;

        // Act
        var results = await host.SimulateAsync(manager, host.Now.AddMinutes(-4));

        // Assert
        Assert.Equal(before, Describe(results.WithManager));
    }

    [Fact]
    public async Task WhenAModeIsRecorded_ThenAnotherOneDoesNotCalculateTheDaysAgain()
    {
        // Arrange
        await using var host = CreateHost();
        using var recording = host.RecordChanges();
        var manager = await host.StartAsync(host.CreateManager(days: 10));
        await RunAsync(host, TimeSpan.FromMinutes(5));
        var results = manager.Comparison!.WithManager;
        var queryCount = host.History.QueryCount;

        // Act
        manager.Loads["Car"].Mode = FlexibleLoadMode.Off;
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert: only what is new, in two updates.
        Assert.InRange(host.History.QueryCount - queryCount, 1, 20);
        Assert.Equal(results.Loads.Single().Energy, manager.Comparison.WithManager.Loads.Single().Energy);
        Assert.Equal(Describe(await host.SimulateAsync(manager, manager.SimulatedUntil!.Value)), Describe(manager.Comparison));
    }

    [Fact]
    public async Task WhenHistoryKnowsNothingAboutTheControl_ThenTheResultsAreThoseOfTheConfiguration()
    {
        // Arrange: as after an update.
        await using var host = CreateHost();
        var manager = host.CreateManager();
        host.Add(EnergyTestHost.ManagerName, manager);

        // Act
        var results = await host.SimulateAsync(manager, host.Now.AddHours(-1));
        manager.Loads["Car"].Mode = FlexibleLoadMode.Off;
        var resultsOff = await host.SimulateAsync(manager, host.Now.AddHours(-1));

        // Assert
        Assert.Empty(results.ActivePeriods);
        Assert.True(results.WithManager.Loads.Single().Energy.Total > 0m);
        Assert.Equal(0m, resultsOff.WithManager.Loads.Single().Energy.Total);
    }

    // Minute by minute, so that the control and the history see the same time.
    private static async Task RunAsync(EnergyTestHost host, TimeSpan time, Action? poll = null)
    {
        for (var end = host.Now + time; host.Now < end;)
        {
            poll?.Invoke();
            var controlTimerCount = GetControlTimerCount(host);
            await host.AdvanceAsync(TimeSpan.FromMinutes(1));
            if (controlTimerCount > 0 && host.Root.Children[EnergyTestHost.ManagerName] is EnergyManager { IsEnabled: true })
            {
                await AsyncTestHelpers.WaitUntilAsync(() => GetControlTimerCount(host) > controlTimerCount, pollInterval: TimeSpan.FromMilliseconds(1));
            }
        }
    }

    // Before the clock goes on, because the control runs on its own thread.
    private static Task WaitUntilRecordedAsync(EnergyTestHost host, bool isControlling) =>
        AsyncTestHelpers.WaitUntilAsync(() => host.RecordedValues.GetValueOrDefault("/Energy/IsControlling") is bool value && value == isControlling);

    private static int GetControlTimerCount(EnergyTestHost host) => host.Time.TimerCount - host.Time.SimulationTimerCount;

    private EnergyTestHost CreateHost()
    {
        var host = new EnergyTestHost();
        host.Context.AddService<IDataDirectoryProvider>(_data);
        return host;
    }
}
