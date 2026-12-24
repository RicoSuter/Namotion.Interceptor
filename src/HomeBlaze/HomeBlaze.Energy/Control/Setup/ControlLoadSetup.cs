using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Setup;

namespace HomeBlaze.Energy.Control.Setup;

/// <summary>
/// A configured load whose device was found.
/// </summary>
/// <param name="Name">The name of the load.</param>
/// <param name="DevicePath">The canonical path of its device.</param>
/// <param name="Settings">The entry of the configuration.</param>
/// <param name="Load">The load that takes setpoints.</param>
/// <param name="DefaultTiming">The timing of the manager.</param>
internal sealed record ControlLoadSetup(
    string Name, string DevicePath, FlexibleLoadAdapter Settings, ISteeredLoad Load, TimingConfiguration DefaultTiming)
{
    /// <summary>
    /// Gets the timing of the load. The settings of the entry come before those of the manager.
    /// </summary>
    /// <param name="model">What the load can draw, or null while it is not known.</param>
    /// <exception cref="EnergyConfigurationException">A setting is invalid.</exception>
    public LoadOptions CreateOptions(LoadPowerModel? model) => ConfigurationCheck.Create($"Load '{Name}', timing", () =>
    {
        var options = DefaultTiming.ApplyTo(new LoadOptions { ChangeThreshold = model is ContinuousPowerModel { Resolution: var step } ? step : 1m });
        options = options with { WhenNoSurplus = Settings.WhenNoSurplus };
        return Settings.Timing?.ApplyTo(options) ?? options;
    });
}
