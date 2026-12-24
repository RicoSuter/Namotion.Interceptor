using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Validation;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Site;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Blazor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>
/// An installation with a grid meter at <c>/Grid</c>, a solar meter at <c>/Solar</c>, a battery at <c>/Battery</c>, a wallbox at <c>/Wallbox</c>,
/// a sensor at <c>/Sensor</c>, a car at <c>/Car</c> and an energy manager without settings at <c>/Energy</c>, which does not run.
/// </summary>
internal sealed class TestInstallation
{
    private readonly TestRoot _root;

    public TestInstallation()
    {
        Time = new FakeTimeProvider(TestResults.Now);
        Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithReadPropertyRecorder()
            .WithRegistry()
            .WithParents()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);
        _root = new TestRoot(context);
        Resolver = new SubjectPathResolver(context, () => _root);
        context.AddService(Resolver);
        Manager = CreateManager();
        Add("Grid", Grid);
        Add("Solar", Solar);
        Add("Battery", Battery);
        Add("Wallbox", Wallbox);
        Add("Sensor", Sensor);
        Add("Car", Car);
        Add("Energy", Manager);
    }

    public FakeTimeProvider Time { get; }

    public SubjectPathResolver Resolver { get; }

    public TestMeter Grid { get; } = new() { Title = "Grid", MeasuredPower = 1200m, TotalExportedEnergy = 5000m };

    public TestMeter Solar { get; } = new() { Title = "Solar", MeasuredPower = 3400m };

    public TestBattery Battery { get; } = new() { Title = "Battery", Power = -2000m, BatteryLevel = 0.64m };

    public TestCharger Wallbox { get; } = new() { Title = "Wallbox", IsPluggedIn = true, ChargingPower = 0m };

    public TestSensor Sensor { get; } = new() { BatteryLevel = 0.9m };

    public TestCar Car { get; } = new() { Title = "Small car" };

    public EnergyManager Manager { get; private set; }

    public DeviceValues Values => new(Manager, Resolver, Time);

    public EnergyConfigurationEditor Editor => new(Manager, Resolver, Time);

    public EnergyManager CreateManager() => new(Resolver, Time, applicationLifetime: null, NullLogger<EnergyManager>.Instance);

    public void Add(string name, IInterceptorSubject subject) =>
        _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children) { [name] = subject };

    public void Remove(string name) =>
        _root.Children = _root.Children.Where(child => child.Key != name).ToDictionary(child => child.Key, child => child.Value);

    /// <summary>Gives the manager the settings of all devices.</summary>
    public void Configure()
    {
        Manager.Site = new EnergySite
        {
            GridMeters = [new PowerMeterReference { Path = "/Grid/MeasuredPower" }],
            ProductionMeters = [new PowerMeterReference { Path = "/Solar/MeasuredPower" }],
            Batteries =
            [
                new BatteryReference
                {
                    PowerPath = "/Battery/Power", LevelPath = "/Battery/BatteryLevel", Capacity = 10m, MaximumChargePower = 5000m, MaximumDischargePower = 4600m
                }
            ]
        };
        Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = "/Wallbox" } };
        Manager.Tariff = new TariffConfiguration { ImportPrice = 0.30m, ExportPrice = 0.08m };
    }

    /// <summary>Replaces the manager by one from a configuration file.</summary>
    public void Load(string json)
    {
        Manager = (EnergyManager)CreateSerializer().Deserialize(json, created: null, _ => { })!;
        Add("Energy", Manager);
    }

    public string Serialize(EnergyManager manager) => CreateSerializer().Serialize(manager);

    public IReadOnlyList<DraftProblem> Validate(EnergyManagerDraft draft) => DraftValidator.Validate(draft, Values, DateOnly.FromDateTime(Time.GetLocalNow().DateTime));

    public ConfigurableSubjectSerializer CreateSerializer()
    {
        var services = new ServiceCollection()
            .AddSingleton(Resolver)
            .AddSingleton<TimeProvider>(Time)
            .AddSingleton<IHostApplicationLifetime>(new ApplicationLifetime(NullLogger<ApplicationLifetime>.Instance))
            .AddSingleton<ILogger<EnergyManager>>(NullLogger<EnergyManager>.Instance)
            .BuildServiceProvider();
        return new ConfigurableSubjectSerializer(new TypeProvider().AddAssembly(typeof(EnergyManager).Assembly), services);
    }
}
