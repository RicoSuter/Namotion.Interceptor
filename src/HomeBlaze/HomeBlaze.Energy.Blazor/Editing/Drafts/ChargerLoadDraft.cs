using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>A wallbox while it is edited.</summary>
public sealed class ChargerLoadDraft : DraftItem
{
    internal ChargerLoadDraft(string name)
        : this(name, new ChargerLoad())
    {
    }

    private ChargerLoadDraft(string name, ChargerLoad load)
    {
        Name = name;
        ChargerPath = load.ChargerPath;
        Mode = load.Mode;
        Priority = load.Priority;
        UnknownCircuit = load.Circuit;
        Allowance = load.Allowance;
        WhenNoSurplus = load.WhenNoSurplus;
        Phases = load.Phases;
        MaximumCurrent = load.MaximumCurrent;
        ReportingDelay = load.ReportingDelay;
        ReturnToOptimizeOnUnplug = load.ReturnToOptimizeOnUnplug;
        WhenDataMissing = load.WhenDataMissing;
        ExternalChange = load.ExternalChange;
        HasOwnTiming = load.Timing is not null;
        Timing = new TimingDraft(load.Timing);
        Vehicles.AddRange(load.Vehicles.Where(vehicle => vehicle.Value is not null).Select(vehicle => VehicleDraft.From(vehicle.Key, vehicle.Value)));
        HasMinimumLevel = Vehicles.Count > 0;
        WhenUnknown = load.WhenUnknown;
    }

    /// <summary>The name in the configuration, which is part of the path under which its results are recorded.</summary>
    internal string Name { get; set; }

    internal string? ChargerPath { get; set; }

    internal FlexibleLoadMode Mode { get; set; }

    internal int Priority { get; set; }

    /// <summary>The cable that the wallbox is connected to, or null.</summary>
    internal CircuitDraft? Circuit { get; set; }

    /// <summary>The name of a cable that does not exist, as long as no <see cref="Circuit"/> is chosen.</summary>
    internal string? UnknownCircuit { get; set; }

    /// <summary>In W.</summary>
    internal decimal Allowance { get; set; }

    internal WhenNoSurplus WhenNoSurplus { get; set; }

    internal int Phases { get; set; }

    /// <summary>In A.</summary>
    internal decimal? MaximumCurrent { get; set; }

    internal TimeSpan ReportingDelay { get; set; }

    internal bool ReturnToOptimizeOnUnplug { get; set; }

    internal WhenDataMissing WhenDataMissing { get; set; }

    internal ExternalChange ExternalChange { get; set; }

    /// <summary>Whether <see cref="Timing"/> is used.</summary>
    internal bool HasOwnTiming { get; set; }

    internal TimingDraft Timing { get; }

    /// <summary>Whether <see cref="Vehicles"/> are used.</summary>
    internal bool HasMinimumLevel { get; set; }

    internal List<VehicleDraft> Vehicles { get; } = [];

    internal WhenUnknown WhenUnknown { get; set; }

    /// <summary>Whether the dialog has chosen the charger and the owner has not changed it since.</summary>
    internal bool IsSuggested { get; set; }

    internal static ChargerLoadDraft From(string name, ChargerLoad load) => new(name, load);

    internal ChargerLoad ToLoad() => new()
    {
        ChargerPath = ChargerPath,
        Mode = Mode,
        Priority = Priority,
        Circuit = Circuit?.Name ?? UnknownCircuit,
        Allowance = Allowance,
        WhenNoSurplus = WhenNoSurplus,
        Phases = Phases,
        MaximumCurrent = MaximumCurrent,
        ReportingDelay = ReportingDelay,
        ReturnToOptimizeOnUnplug = ReturnToOptimizeOnUnplug,
        WhenDataMissing = WhenDataMissing,
        ExternalChange = ExternalChange,
        Timing = HasOwnTiming ? Timing.ToConfiguration() : null,
        Vehicles = HasMinimumLevel ? Vehicles.ToDictionary(vehicle => vehicle.Name, vehicle => vehicle.ToConfiguration()) : [],
        WhenUnknown = WhenUnknown
    };
}
