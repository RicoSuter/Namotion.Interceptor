using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.Energy.Site.Reading.Values;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// The readings of one cycle: all loads first, then the meters and batteries.
/// </summary>
/// <param name="manager">The manager with the configuration.</param>
internal sealed class ControlReadings(EnergyManager manager)
{
    private readonly LiveValueReader _values = new(manager.PathResolver, manager, manager.TimeProvider);
    private string[] _paths = [];
    private SiteReader? _siteReader;
    private LoadPowerReader? _loadReader;
    private long? _missingSince;

    /// <summary>
    /// The power flows of the site, or null when an input is missing.
    /// </summary>
    public SiteReading? Reading { get; private set; }

    /// <summary>
    /// The first missing input as a sentence, or null.
    /// </summary>
    public string? Problem { get; private set; }

    /// <summary>
    /// Whether the power flows have been missing for longer than <see cref="LiveValue.StaleTimeout"/>.
    /// </summary>
    public bool IsMissing { get; private set; }

    /// <summary>
    /// Whether the power flows are missing for a shorter time, so that everything should stay as it is.
    /// </summary>
    public bool IsUncertain => Reading is null && !IsMissing;

    /// <summary>
    /// Reads everything.
    /// </summary>
    public void Read(EnergySite site, IReadOnlyCollection<ManagedLoad> loads, DateTimeOffset now)
    {
        foreach (var load in loads)
        {
            ReadDevice(load, now);
        }

        // What a reader remembers belongs to the meters.
        string[] paths = [.. site.GridMeters.Select(meter => meter.Path!), .. site.Batteries.SelectMany(battery => new[] { battery.PowerPath!, battery.LevelPath! })];
        if (_siteReader is null || !paths.AsSpan().SequenceEqual(_paths))
        {
            (_siteReader, _paths) = (new SiteReader(_values, manager.TimeProvider), paths);
        }

        var result = _siteReader.Read(site, loads.Where(load => load.Setup is not null).ToDictionary(load => load.DevicePath, load => load.Reading!));
        Reading = result.Reading;
        Problem = result.Missing.IsEmpty ? null : string.Join(" ", result.Missing.Select(missing => missing.Message));
        if (Reading is not null)
        {
            (IsMissing, _missingSince) = (false, null);
            return;
        }

        _missingSince ??= manager.TimeProvider.GetTimestamp();
        IsMissing = IsMissing || result.Missing.Any(missing => missing.IsTimedOut)
            || manager.TimeProvider.GetElapsedTime(_missingSince.Value) >= LiveValue.StaleTimeout;
    }

    /// <summary>
    /// Reads only one load, for example while it is given back.
    /// </summary>
    public void ReadDevice(ManagedLoad load, DateTimeOffset now)
    {
        _loadReader ??= new LoadPowerReader(_values, manager.TimeProvider);
        var settings = load.Setup?.Settings ?? HandBackLoads.Create(manager, load.Controller.Saved);
        var name = load.Setup?.Name ?? load.DevicePath;
        _ = LoadErrors.Run(name, () =>
        {
            var reading = _loadReader.Read(name, settings, load.Controller.CurrentCommand, load.Allocation.MeasuredDraw);
            load.Observe(HandBackLoads.FindLoad(manager, load), reading, _loadReader.GetMeasurement(name), now);
            return true;
        });
    }
}
