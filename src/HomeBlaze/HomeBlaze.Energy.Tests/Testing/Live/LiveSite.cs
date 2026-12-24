using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.Energy.Site.Reading.Values;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Virtual;
using HomeBlaze.Virtual.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Energy.Tests.Testing.Live;

/// <summary>
/// The devices of a house in the graph, and the readers of an energy manager that is not started.
/// </summary>
internal sealed class LiveSite : IAsyncDisposable
{
    private readonly EnergyTestHost _host = new(recordedDays: 0);
    private readonly LiveValueReader _values;
    private readonly SiteReader _siteReader;
    private readonly LoadPowerReader _loadReader;

    public LiveSite(params (string Name, IInterceptorSubject Device)[] devices)
    {
        foreach (var (name, device) in devices)
        {
            _host.Add(name, device);
        }

        Manager = _host.CreateManager();
        _host.Add(EnergyTestHost.ManagerName, Manager);
        _values = new LiveValueReader(_host.Resolver, Manager, _host.Time);
        _siteReader = new SiteReader(_values, _host.Time);
        _loadReader = new LoadPowerReader(_values, _host.Time);
    }

    public EnergyManager Manager { get; }

    public DateTimeOffset Now => _host.Now;

    /// <summary>Lets the devices change their values now, or at the time that they claim.</summary>
    public void Write(Action change, DateTimeOffset? at = null)
    {
        using (SubjectChangeContext.WithChangedTimestamp(at ?? Now))
        {
            change();
        }
    }

    public void Add(string name, IInterceptorSubject device) => Write(() => _host.Add(name, device));

    public void AddVirtual(string name, IReadOnlyDictionary<string, VirtualProperty> properties) =>
        Add(name, new VirtualSubject(_host.Resolver, NullLogger<VirtualSubject>.Instance) { Properties = properties });

    public void Advance(TimeSpan duration) => _host.Time.Advance(duration);

    public void SetClockBack(TimeSpan duration) => _host.Time.SetClockBack(duration);

    /// <summary>Reads the site after its loads.</summary>
    public SiteReadingResult ReadSite(params (string Name, LoadPowerReading Reading)[] loads) =>
        _siteReader.Read(Manager.Site, loads.ToDictionary(load => load.Name, load => load.Reading));

    /// <summary>Reads the site after every control interval until the duration has passed, and returns the last reading.</summary>
    public SiteReadingResult ReadSiteFor(TimeSpan duration, Action? beforeReading = null)
    {
        var result = ReadSite();
        for (var elapsed = TimeSpan.Zero; elapsed < duration; elapsed += AllocationScenario.ControlInterval)
        {
            Advance(AllocationScenario.ControlInterval);
            beforeReading?.Invoke();
            result = ReadSite();
        }

        return result;
    }

    public LoadPowerReading ReadLoad(LoadCommand? lastCommand = null, decimal? measuredDraw = null, string name = "Car") =>
        _loadReader.Read(name, Manager.Loads[name], lastCommand, measuredDraw);

    public void SetLoad(FlexibleLoadAdapter load, string name = "Car") =>
        Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(Manager.Loads) { [name] = load };

    public ValueTask DisposeAsync() => _host.DisposeAsync();
}
