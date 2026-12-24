using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests;

/// <summary>An energy manager that runs as a hosted service next to its simulation.</summary>
public sealed class EnergyManagerControlTests : IDisposable
{
    private readonly TestDataDirectory _data = new();
    private readonly TestMeter _grid = new();

    [Theory]
    [InlineData(EnergyManagerMode.Simulation, false)]
    [InlineData(EnergyManagerMode.Simulation, true)]
    [InlineData(EnergyManagerMode.Active, false)]
    public async Task WhenTheControlIsNotSwitchedOnTwice_ThenItSendsNothingAndDoesNothing(EnergyManagerMode mode, bool isEnabled)
    {
        // Arrange
        await using var host = CreateHost(out var charger);
        var manager = host.CreateManager();
        Assert.Equal((EnergyManagerMode.Simulation, false), (manager.Mode, manager.IsEnabled));
        (manager.Mode, manager.IsEnabled) = (mode, isEnabled);
        manager.Circuits = mode == EnergyManagerMode.Simulation
            ? new Dictionary<string, CircuitConfiguration> { ["Cable"] = new() { MaximumCurrent = 10m } }
            : [];

        // Act: the only timer is the one of the simulation.
        await host.StartAsync(manager);
        var timerCount = host.Time.TimerCount;
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal(timerCount + 1, host.Time.TimerCount);
        Assert.Empty(charger.Commands);
        Assert.Equal((ControlState.Off, null), (manager.Control, manager.ControlMessage));
        Assert.False(Directory.Exists(_data.DataDirectory));
    }

    [Fact]
    public async Task WhenTheControlWasNeverSwitchedOn_ThenTheWarningAboutACableStillFollowsTheWallbox()
    {
        // Arrange
        await using var host = CreateHost(out var charger);
        var manager = host.CreateManager();
        manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Cable"] = new() { MaximumCurrent = 10m } };
        manager.Mode = EnergyManagerMode.Active;
        manager.Loads["Car"].Circuit = "Cable";

        // Act
        await host.StartAsync(manager);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => manager.ControlMessage is not null);
        Assert.Contains(ControlTexts.CircuitUnprotected("Cable", 11040m, 6900m, ControlState.Off), manager.ControlMessage, StringComparison.Ordinal);

        // Act
        charger.Situation = charger.Situation with { Current = 10 };
        charger.Poll();
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => manager.ControlMessage is null);
        Assert.Empty(charger.Commands);
    }

    [Fact]
    public async Task WhenItIsSwitchedOnAndTheHostStops_ThenTheCarIsPausedAndGivenBack()
    {
        // Arrange
        await using var host = CreateHost(out var charger);
        var manager = await host.StartAsync();

        // Act: without a saved configuration, as an automation does it.
        manager.Mode = EnergyManagerMode.Active;
        manager.IsEnabled = true;
        await AsyncTestHelpers.WaitUntilAsync(() => manager.Control == ControlState.Active);
        await RunUntilAsync(
            host, charger, () => charger.Situation.IsPaused && manager.Loads["Car"] is { Control: LoadControlState.Steering, RequestedPower: 0m });

        // Act
        await ((IHostedService)manager).StopAsync(CancellationToken.None);

        // Assert: what the charger has not shown yet is left to the next start.
        Assert.Equal((false, 16), (charger.Situation.IsPaused, charger.Situation.Current));
        Assert.Equal((ControlState.Off, ServiceStatus.Stopped), (manager.Control, manager.Status));
        Assert.Single(_data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheMeterDoesNotAnswerAnymore_ThenTheOwnerGetsAMessage()
    {
        // Arrange
        await using var host = CreateHost(out var charger);
        var phone = new TestRecipient();
        host.Add("Phone", phone);
        var manager = await host.StartAsync(CreateActiveManager(host));
        await RunUntilAsync(host, charger, () => charger.Situation.IsPaused);

        // Act & Assert: the clock does not wait for the calls to the charger here, so there can be a message about them as well.
        _grid.Power = null;
        await RunUntilAsync(
            host, () => phone.Messages.Any(message => message.Contains("Grid meter 1 reports no power.", StringComparison.Ordinal)), () => charger.Poll());
        Assert.Equal(ControlState.DataMissing, manager.Control);
    }

    [Fact]
    public async Task WhenARecipientIsNotFound_ThenTheStatusSaysIt()
    {
        // Arrange: devices can still be loading after a start.
        await using var host = CreateHost(out _);
        var manager = host.CreateManager();
        manager.NotificationTargets = ["/Phone", "/Gone"];
        host.Add("Phone", new TestRecipient());

        // Act
        await host.StartAsync(manager);
        Assert.Null(manager.StatusMessage);
        for (var minute = 0; minute < 6; minute++)
        {
            await host.AdvanceAsync(TimeSpan.FromMinutes(1));
        }

        // Assert
        Assert.Equal((ServiceStatus.Running, "NotificationTargets: nobody at '/Gone' can get messages."), (manager.Status, manager.StatusMessage));

        // Act
        manager.NotificationTargets = ["/Phone"];
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Null(manager.StatusMessage);
    }

    [Fact]
    public async Task WhenTheHostStopsItsDevicesAtTheSameTime_ThenTheCarIsGivenBackBefore()
    {
        // Arrange: a real host that starts and stops all subjects.
        await using var graph = CreateHost(out _);
        var charger = new HostedCharger(graph.Time);
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton(graph.Resolver).AddSingleton<TimeProvider>(graph.Time);
        graph.Context.WithHostedServices(builder.Services);
        using var host = builder.Build();
        graph.ApplicationLifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        graph.Add("Charger", charger);
        var manager = CreateActiveManager(graph);
        graph.Add(EnergyTestHost.ManagerName, manager);
        await host.StartAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => manager.Control == ControlState.Active);
        await RunUntilAsync(graph, charger, () => charger.Situation.IsPaused);

        // Act
        await host.StopAsync();

        // Assert
        Assert.Equal((false, 16), (charger.Situation.IsPaused, charger.Situation.Current));
        Assert.Equal((ControlState.Off, ServiceStatus.Stopped), (manager.Control, manager.Status));
    }

    [Fact]
    public async Task WhenTheManagerIsRemovedFromTheGraph_ThenItStillGivesItsDevicesBack()
    {
        // Arrange
        await using var host = CreateHost(out var charger);
        var manager = CreateActiveManager(host);
        await host.StartAsync(manager);
        await RunUntilAsync(host, charger, () => charger.Situation.IsPaused);

        // Act: as the host does it, the manager leaves first and is stopped then.
        host.Root.Children = host.Root.Children.Where(child => child.Key != EnergyTestHost.ManagerName).ToDictionary();
        await ((IHostedService)manager).StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal((false, 16), (charger.Situation.IsPaused, charger.Situation.Current));
    }

    [Fact]
    public async Task WhenAChargerHangsWhileTheHostStops_ThenTheStopEndsAfterEightSeconds()
    {
        // Arrange
        await using var host = CreateHost(out var charger);
        var manager = CreateActiveManager(host);
        await host.StartAsync(manager);
        await RunUntilAsync(host, charger, () => charger.Situation.IsPaused);
        var timerCount = host.Time.TimerCount;
        charger.Answer = () => Task.Delay(Timeout.Infinite);

        // Act
        var stop = ((IHostedService)manager).StopAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Time.TimerCount > timerCount);
        host.Time.Advance(TimeSpan.FromSeconds(7.9));
        Assert.False(stop.IsCompleted);
        host.Time.Advance(TimeSpan.FromSeconds(0.1));

        // Assert
        await stop.WaitAsync(TestTimeouts.Default);
        Assert.Single(_data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheConfigurationGetsInvalid_ThenTheCarIsGivenBack()
    {
        // Arrange
        await using var host = CreateHost(out var charger);
        var manager = CreateActiveManager(host);
        await host.StartAsync(manager);
        await RunUntilAsync(host, charger, () => charger.Situation.IsPaused);

        // Act
        manager.Site.Voltage = 0;
        await manager.ApplyConfigurationAsync(CancellationToken.None);
        await RunUntilAsync(host, charger, () => !charger.Situation.IsPaused);

        // Assert: the simulation has its own status.
        await AsyncTestHelpers.WaitUntilAsync(() => manager is { Control: ControlState.Error, Status: ServiceStatus.Error });
        Assert.Contains("Voltage is 0", manager.ControlMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheManagerIsActive_ThenItsSimulationIsTheSame()
    {
        // Arrange
        var results = new List<string>();
        foreach (var isEnabled in new[] { false, true })
        {
            await using var host = CreateHost(out var charger);
            var manager = CreateActiveManager(host);
            manager.IsEnabled = isEnabled;
            await host.StartAsync(manager);

            // Act
            await RunUntilAsync(host, charger, () => host.Now.Hour == 12, isEnabled ? 30 : 60);

            // Assert
            Assert.Equal(isEnabled, charger.Commands.Count > 0);
            await manager.ApplyConfigurationAsync(CancellationToken.None);
            await AsyncTestHelpers.WaitUntilAsync(() => manager.SimulatedUntil == host.Now.AddMinutes(-3.5));
            results.Add(Describe(manager.Comparison));
        }

        Assert.Equal(results[0], results[1]);
    }

    public void Dispose() => _data.Dispose();

    private EnergyTestHost CreateHost(out SteerableCharger charger)
    {
        var host = new EnergyTestHost();
        host.Context.AddService<IDataDirectoryProvider>(_data);
        charger = new SteerableCharger(host.Time);
        host.Add("Charger", charger);
        host.Add("Grid", _grid);
        return host;
    }

    private static EnergyManager CreateActiveManager(EnergyTestHost host)
    {
        var manager = host.CreateManager();
        (manager.Mode, manager.IsEnabled) = (EnergyManagerMode.Active, true);
        return manager;
    }

    // Each step waits until the control has made its step and waits for the next one, or the simulation when nothing is controlled.
    private Task RunUntilAsync(EnergyTestHost host, SteerableCharger charger, Func<bool> condition, int seconds = 30)
    {
        var step = 0;
        return RunUntilAsync(host, condition, Poll, seconds);

        void Poll()
        {
            using (SubjectChangeContext.WithChangedTimestamp(host.Now))
            {
                _grid.Power = 500m + step++ % 7 + charger.Situation.Power;
            }

            charger.Poll();
        }
    }

    private static async Task RunUntilAsync(EnergyTestHost host, Func<bool> condition, Action? poll = null, int seconds = 30)
    {
        for (var step = 0; step < 2000 && !condition(); step++)
        {
            poll?.Invoke();
            var timerCount = GetTimerCount();
            await host.AdvanceWithoutManagerAsync(TimeSpan.FromSeconds(seconds));
            await AsyncTestHelpers.WaitUntilAsync(() => GetTimerCount() > timerCount || condition(), pollInterval: TimeSpan.FromMilliseconds(1));
        }

        await AsyncTestHelpers.WaitUntilAsync(condition);

        // The other one can make any number of steps meanwhile.
        int GetTimerCount() => TimeSpan.FromSeconds(seconds) == ControlLoop.Interval ? host.Time.ControlTimerCount : host.Time.SimulationTimerCount;
    }
}
