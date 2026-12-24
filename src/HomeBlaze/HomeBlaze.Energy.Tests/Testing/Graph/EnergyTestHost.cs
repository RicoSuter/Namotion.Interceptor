using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Recording.RealManager;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Energy.Site;
using HomeBlaze.History;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>
/// A graph with a grid meter at <c>/Grid</c>, an inverter at <c>/Inverter</c>, a charger at <c>/Charger</c>, a history at <c>/History</c> and
/// energy managers that read them. Every day, 8 kW of sun shine from 10:00 to 16:00, the house needs 500 W, and a car that is plugged in from
/// 07:00 to 19:00 charges 11.04 kWh at once.
/// </summary>
internal sealed class EnergyTestHost : IAsyncDisposable
{
    public const string ManagerName = "Energy";

    private readonly List<EnergyManager> _started = [];

    /// <param name="now">The current time.</param>
    /// <param name="recordedDays">The recording starts this number of days and an hour before the current time and continues after it.</param>
    public EnergyTestHost(DateTimeOffset? now = null, int recordedDays = 10)
    {
        Time = new CountingTimeProvider(now ?? RandomDays.Start);
        Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        Context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithService<IPropertyLifecycleHandler>(() => Attributes, handler => handler is HeldAttributeInitializer);
        Root = new TestRoot(Context);
        Resolver = new SubjectPathResolver(Context, () => Root);
        Context.AddService(Resolver);

        var start = Time.GetUtcNow();
        House = new RecordedHouse(start.AddDays(-recordedDays).AddHours(-1), start);
        RecordDays(start.AddDays(-recordedDays), count: recordedDays + 3);
        History = new TestHistory(House.Store);
        Add("History", History);
        Add("Grid", new TestMeter());
        Add("Inverter", new TestMeter());
        Add("Charger", Charger);
    }

    public IInterceptorSubjectContext Context { get; }

    public TestRoot Root { get; }

    public SubjectPathResolver Resolver { get; }

    public CountingTimeProvider Time { get; }

    public RecordedHouse House { get; }

    public TestHistory History { get; }

    public TestCharger Charger { get; } = new();

    public HeldAttributeInitializer Attributes { get; } = new();

    public MessageLogger Logger { get; } = new();

    /// <summary>The last values by their path that <see cref="RecordChanges"/> has recorded.</summary>
    public ConcurrentDictionary<string, object?> RecordedValues { get; } = new();

    public DateTimeOffset Now => Time.GetUtcNow();

    /// <summary>Attaches the subject under <c>/name</c>, replacing the subject that had the name.</summary>
    public void Add(string name, IInterceptorSubject subject) =>
        Root.Children = new Dictionary<string, IInterceptorSubject>(Root.Children) { [name] = subject };

    /// <summary>The lifetime of a real host, for the managers that are created after it was set.</summary>
    public IHostApplicationLifetime? ApplicationLifetime { get; set; }

    /// <summary>Creates a valid manager for the last days, not attached yet.</summary>
    public EnergyManager CreateManager(int days = 2)
    {
        var manager = new EnergyManager(Resolver, Time, ApplicationLifetime, Logger)
        {
            SimulationStart = DateOnly.FromDateTime(Now.UtcDateTime.AddDays(-days)),
            Site = new EnergySite
            {
                GridMeters = [new PowerMeterReference { Path = "/Grid/Power" }],
                ProductionMeters = [new PowerMeterReference { Path = "/Inverter/Power" }]
            },
            Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = "/Charger" } }
        };
        manager.Tariff.ImportPrice = 0.3m;
        manager.Tariff.ExportPrice = 0.1m;
        return manager;
    }

    /// <summary>Creates what a dialog changes the configuration of a manager with.</summary>
    public EnergyConfigurationEditor CreateEditor(EnergyManager manager) => new(manager, Resolver, Time);

    /// <summary>Creates the serializer of configuration files, whose managers are not attached yet.</summary>
    public ConfigurableSubjectSerializer CreateSerializer()
    {
        var services = new ServiceCollection()
            .AddSingleton(Resolver)
            .AddSingleton<TimeProvider>(Time)
            .AddSingleton<ILogger<EnergyManager>>(Logger)
            .AddSingleton<IHostApplicationLifetime>(new ApplicationLifetime(NullLogger<ApplicationLifetime>.Instance))
            .BuildServiceProvider();
        return new ConfigurableSubjectSerializer(new TypeProvider().AddAssembly(typeof(EnergyManager).Assembly), services);
    }

    /// <summary>Attaches a manager and waits until it has finished its first update.</summary>
    public async Task<EnergyManager> StartAsync(EnergyManager? manager = null, string name = ManagerName)
    {
        manager ??= CreateManager();
        Add(name, manager);
        await RunUpdateAsync(() => StartWithoutWaitingAsync(manager));
        return manager;
    }

    public async Task StartWithoutWaitingAsync(EnergyManager manager)
    {
        _started.Add(manager);
        await ((IHostedService)manager).StartAsync(CancellationToken.None);
    }

    /// <summary>Advances the time, also of the history, and waits until a started manager has finished the update that this causes.</summary>
    public Task AdvanceAsync(TimeSpan time) => RunUpdateAsync(() => AdvanceWithoutManagerAsync(time));

    /// <summary>Advances the time, also of the history.</summary>
    public Task AdvanceWithoutManagerAsync(TimeSpan time)
    {
        House.Now += time;
        Time.Advance(time);
        return Task.CompletedTask;
    }

    /// <summary>Does something that causes one update and waits until it is finished.</summary>
    public async Task RunUpdateAsync(Func<Task> action)
    {
        var timerCount = Time.SimulationTimerCount;
        await action();
        await AsyncTestHelpers.WaitUntilAsync(() => Time.SimulationTimerCount > timerCount, pollInterval: TimeSpan.FromMilliseconds(5));
    }

    /// <summary>
    /// Records what the energy managers and their loads show from now on, as the history of an installation does it: only changes, and nothing at the start.
    /// </summary>
    public IDisposable RecordChanges() => Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
    {
        if (change.Property.Subject is EnergyManager or FlexibleLoadAdapter
            && change.Property.TryGetRegisteredProperty() is { } property
            && property.HasHistory()
            && property.GetHistoryPath(Resolver) is { } path)
        {
            var value = change.GetNewValue<object?>();
            House.Record(path, Now, value, property.Type);
            RecordedValues[path] = value;
        }
    });

    /// <summary>Creates the setup of the simulation of an attached manager.</summary>
    public SimulationSetup CreateSetup(EnergyManager manager) =>
        new SimulationSetupBuilder(manager, new RecordedPaths(Resolver, manager), Time.LocalTimeZone).Build(Now);

    /// <summary>Simulates the configuration of a manager in one run that knows nothing from before.</summary>
    public async Task<SimulationComparison> SimulateAsync(EnergyManager manager, DateTimeOffset until)
    {
        var setup = await new RecordedModes(() => [House.Store]).ApplyAsync(CreateSetup(manager), Now, CancellationToken.None);
        var engine = new SimulationEngine(setup.Options);
        return engine.Run(engine.Start(setup.Start), await House.ReadAsync(setup.Sources, setup.Start, until), cancellationToken: CancellationToken.None).Results;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var manager in _started)
        {
            await ((IHostedService)manager).StopAsync(CancellationToken.None);
        }
    }

    private void RecordDays(DateTimeOffset start, int count)
    {
        House.RecordPluggedIn("/Charger/IsPluggedIn", start.AddHours(-1), false);
        Record(start.AddHours(-1), production: 0m, charging: 0m);
        for (var day = start; day < start.AddDays(count); day = day.AddDays(1))
        {
            House.RecordPluggedIn("/Charger/IsPluggedIn", day.AddHours(7), true);
            Record(day.AddHours(7), production: 0m, charging: 11040m);
            Record(day.AddHours(8), production: 0m, charging: 0m);
            Record(day.AddHours(10), production: 8000m, charging: 0m);
            Record(day.AddHours(16), production: 0m, charging: 0m);
            House.RecordPluggedIn("/Charger/IsPluggedIn", day.AddHours(19), false);
        }
    }

    private void Record(DateTimeOffset time, decimal production, decimal charging) => House
        .Record("/Grid/Power", time, 500m + charging - production)
        .Record("/Inverter/Power", time, production)
        .Record("/Charger/ChargingPower", time, charging);
}
