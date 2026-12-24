using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Configuration.Notifications;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>
/// The configuration of an energy manager while it is edited: read once from the manager, changed only here, and written to the manager as a whole on
/// save. It holds the values of the configuration as they are, so that what nobody changes is saved as it was.
/// </summary>
public sealed class EnergyManagerDraft : DraftItem
{
    private EnergyManagerDraft(EnergyManager manager)
    {
        Title = manager.Title;
        SimulationStart = manager.SimulationStart;
        Site = new SiteDraft(manager.Site);
        Circuits.AddRange(manager.Circuits.Where(circuit => circuit.Value is not null).Select(circuit => CircuitDraft.From(circuit.Key, circuit.Value)));
        Loads.AddRange(manager.Loads.Where(load => load.Value is ChargerLoad).Select(load => ChargerLoadDraft.From(load.Key, (ChargerLoad)load.Value)));
        Timing = new TimingDraft(manager.Timing);
        Tariff = new TariffDraft(manager.Tariff);
        NotifyAbout = manager.NotifyAbout;
        NotificationTargets.AddRange(manager.NotificationTargets);
        HasOwnTargets = NotificationTargets.Count > 0;
        ConnectCircuits();
    }

    internal string? Title { get; set; }

    internal DateOnly? SimulationStart { get; set; }

    internal SiteDraft Site { get; }

    internal List<CircuitDraft> Circuits { get; } = [];

    internal List<ChargerLoadDraft> Loads { get; } = [];

    /// <summary>The names of all loads.</summary>
    internal IEnumerable<string> LoadNames => Loads.Select(load => load.Name);

    internal TimingDraft Timing { get; }

    internal TariffDraft Tariff { get; }

    internal NotificationTopics NotifyAbout { get; set; }

    /// <summary>Whether only <see cref="NotificationTargets"/> get the messages, and not everybody.</summary>
    internal bool HasOwnTargets { get; set; }

    /// <summary>The addresses of those who get the messages.</summary>
    internal List<string> NotificationTargets { get; } = [];

    /// <summary>All addresses that are entered.</summary>
    internal IEnumerable<string> Paths => Site.GridMeters.Concat(Site.ProductionMeters).Select(meter => meter.Path)
        .Concat(Site.Batteries.SelectMany(battery => new[] { battery.PowerPath, battery.LevelPath }))
        .Concat(Loads.Select(load => load.ChargerPath))
        .OfType<string>();

    internal static EnergyManagerDraft From(EnergyManager manager) => new(manager);

    /// <summary>Writes the configuration to the manager. The names of loads and circuits, and of the cars of a load, must be unique.</summary>
    internal void ApplyTo(EnergyManager manager)
    {
        manager.Title = string.IsNullOrWhiteSpace(Title) ? null : Title;
        manager.SimulationStart = SimulationStart;
        manager.Site = Site.ToSite();
        manager.Circuits = Circuits.ToDictionary(circuit => circuit.Name, circuit => circuit.ToConfiguration());
        manager.Loads = Loads.ToDictionary(load => load.Name, load => (FlexibleLoadAdapter)load.ToLoad());
        manager.Timing = Timing.ToConfiguration();
        manager.Tariff = Tariff.ToConfiguration();
        manager.NotifyAbout = NotifyAbout;
        manager.NotificationTargets = HasOwnTargets ? [.. NotificationTargets] : [];
    }

    /// <summary>Removes a cable and takes it away from the wallboxes and cables that are connected to it.</summary>
    internal void RemoveCircuit(CircuitDraft circuit)
    {
        Circuits.Remove(circuit);
        foreach (var load in Loads.Where(load => load.Circuit == circuit))
        {
            load.Circuit = null;
        }

        foreach (var child in Circuits.Where(child => child.Parent == circuit))
        {
            child.Parent = null;
        }
    }

    private void ConnectCircuits()
    {
        foreach (var load in Loads)
        {
            load.Circuit = Find(load.UnknownCircuit);
            load.UnknownCircuit = load.Circuit is null ? load.UnknownCircuit : null;
        }

        foreach (var circuit in Circuits)
        {
            circuit.Parent = Find(circuit.UnknownParent);
            circuit.UnknownParent = circuit.Parent is null ? circuit.UnknownParent : null;
        }

        CircuitDraft? Find(string? name) => Circuits.Find(circuit => circuit.Name == name);
    }
}
