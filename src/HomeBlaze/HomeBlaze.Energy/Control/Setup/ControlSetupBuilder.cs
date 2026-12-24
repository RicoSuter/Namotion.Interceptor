using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Setup;

namespace HomeBlaze.Energy.Control.Setup;

/// <summary>
/// Creates the setup of the control from the configuration of an energy manager. What cannot be simulated cannot be controlled either.
/// </summary>
internal static class ControlSetupBuilder
{
    /// <summary>
    /// Creates the setup and checks the whole configuration.
    /// </summary>
    /// <param name="manager">The manager.</param>
    /// <param name="now">The current time.</param>
    /// <exception cref="EnergyConfigurationException">The configuration is invalid.</exception>
    public static ControlSetup Build(EnergyManager manager, DateTimeOffset now)
    {
        ConfigurationCheck.ThrowIfUndefined("Energy manager", nameof(manager.Mode), manager.Mode);
        var paths = new RecordedPaths(manager.PathResolver, manager);
        var simulation = new SimulationSetupBuilder(manager, paths, manager.TimeProvider.LocalTimeZone).Build(now);

        var loads = ImmutableArray.CreateBuilder<ControlLoadSetup>();
        var missing = ImmutableArray.CreateBuilder<string>();
        foreach (var (name, settings) in manager.Loads)
        {
            CheckSettings(name, settings, manager);
            if (FindDevicePath(manager, settings) is { } devicePath)
            {
                var setup = new ControlLoadSetup(name, devicePath, settings, settings.FindLoad(), manager.Timing);
                _ = setup.CreateOptions(model: null);
                loads.Add(setup);
            }
            else
            {
                missing.Add(name);
            }
        }

        if (loads.GroupBy(load => load.DevicePath, DeviceIdentity.PathComparer).FirstOrDefault(group => group.Count() > 1) is { } same)
        {
            throw new EnergyConfigurationException($"The loads '{string.Join("' and '", same.Select(load => load.Name))}' have the same device.");
        }

        return new ControlSetup(
            simulation.Options.Site, simulation.Options.Circuits, [.. simulation.Sources.Grid.Select(meter => meter.Path)], loads.ToImmutable(), missing.ToImmutable());
    }

    /// <summary>
    /// Finds the canonical path of the device of a load, or null while it is missing.
    /// </summary>
    public static string? FindDevicePath(EnergyManager manager, FlexibleLoadAdapter settings) =>
        settings.FindDevice() is { } device ? manager.PathResolver.GetPath(device, PathStyle.Canonical) : null;

    private static void CheckSettings(string name, FlexibleLoadAdapter settings, EnergyManager manager)
    {
        var entry = $"Load '{name}'";
        ConfigurationCheck.ThrowIfUndefined(entry, nameof(settings.WhenDataMissing), settings.WhenDataMissing);
        ConfigurationCheck.ThrowIfUndefined(entry, nameof(settings.ExternalChange), settings.ExternalChange);
        if (!string.IsNullOrWhiteSpace(settings.Circuit) && !manager.Circuits.ContainsKey(settings.Circuit))
        {
            throw new EnergyConfigurationException($"{entry}: there is no circuit '{settings.Circuit}'.");
        }
    }
}
