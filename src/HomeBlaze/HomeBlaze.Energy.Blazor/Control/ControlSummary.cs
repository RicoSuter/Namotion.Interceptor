using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Blazor.Control.Live;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Services;
using MudBlazor;

namespace HomeBlaze.Energy.Blazor.Control;

/// <summary>
/// Whether wallboxes are controlled now, and by whom, in a few words.
/// </summary>
/// <param name="Text">The words.</param>
/// <param name="Icon">Their icon.</param>
/// <param name="Color">Primary while something is controlled, a warning when the control does not work, and the default otherwise.</param>
internal sealed record ControlSummary(string Text, string Icon, Color Color)
{
    /// <summary>Whether wallboxes are controlled now, so that it must be seen at one glance.</summary>
    public bool IsControlling { get; private init; }

    /// <param name="manager">The energy manager.</param>
    /// <param name="resolver">Resolves the addresses of the wallboxes.</param>
    /// <param name="now">The current time.</param>
    public static ControlSummary Create(EnergyManager manager, SubjectPathResolver resolver, DateTimeOffset now)
    {
        if (manager.Status == ServiceStatus.Stopped)
        {
            return new ControlSummary("Not running, nothing is controlled", Icons.Material.Outlined.Stop, Color.Default);
        }

        return manager.IsControlSwitchedOn() ? DescribeControl(manager) : DescribeSimulation(manager, resolver, now);
    }

    /// <summary>Gets "your wallbox" or "your wallboxes".</summary>
    public static string GetWallboxes(EnergyManager manager) => manager.Loads.Count == 1 ? "your wallbox" : "your wallboxes";

    private static ControlSummary DescribeControl(EnergyManager manager) => manager.Control switch
    {
        ControlState.Active => new ControlSummary($"Controls {GetWallboxes(manager)}", Icons.Material.Filled.Bolt, Color.Primary) { IsControlling = true },
        ControlState.DataMissing => new ControlSummary("On, but the spare solar power is not known", Icons.Material.Filled.Warning, Color.Warning),
        ControlState.Error => new ControlSummary("On, but cannot control", Icons.Material.Filled.Warning, Color.Warning),
        _ => new ControlSummary("Starts to control", Icons.Material.Outlined.HourglassEmpty, Color.Primary)
    };

    // By what the wallboxes have, because a problem or the first moment after the switch says nothing about them.
    private static ControlSummary DescribeSimulation(EnergyManager manager, SubjectPathResolver resolver, DateTimeOffset now)
    {
        var held = manager.Loads.Where(load => load.Value?.Control is not (null or LoadControlState.NotControlled)).ToArray();
        if (manager.Control == ControlState.GivingBack || Array.Exists(held, load => load.Value.Control != LoadControlState.KeptOff))
        {
            return new ControlSummary($"Gives {GetWallboxes(manager)} back", Icons.Material.Outlined.HourglassEmpty, Color.Primary);
        }

        if (held.Length > 0)
        {
            var isPaused = Array.TrueForAll(held, load => LiveDevice.Read(manager, load.Value, resolver, now).IsPaused);
            var (stays, stay) = isPaused ? ("stays paused", "stay paused") : ("is still limited", "are still limited");
            return new ControlSummary(
                $"Simulation, but {(held.Length == 1 ? $"{LoadNames.Get(manager)[held[0].Key]} {stays}" : $"{held.Length} wallboxes {stay}")}", Icons.Material.Outlined.PauseCircle, Color.Warning);
        }

        // Nobody knows what is still held while the saved files cannot be read.
        if (manager.Control == ControlState.Error)
        {
            return new ControlSummary("Simulation, but with a problem", Icons.Material.Filled.Warning, Color.Warning);
        }

        return OtherManagers.Find(manager, resolver) is [var other, ..]
            ? new ControlSummary($"Simulation, \"{other.Manager.GetTitle()}\" controls {GetWallboxes(manager)}", Icons.Material.Outlined.Visibility, Color.Default)
            : new ControlSummary("Simulation, nothing is controlled", Icons.Material.Outlined.Visibility, Color.Default);
    }
}
