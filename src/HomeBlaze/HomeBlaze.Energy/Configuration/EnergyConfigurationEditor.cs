using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// What a dialog needs to change the configuration of an energy manager without saving something that the manager rejects or losing something
/// unnoticed.
/// </summary>
/// <param name="manager">The manager that is edited.</param>
/// <param name="pathResolver">Resolves the paths of the configuration.</param>
/// <param name="timeProvider">The clock with the time zone of the installation.</param>
public sealed class EnergyConfigurationEditor(EnergyManager manager, SubjectPathResolver pathResolver, TimeProvider timeProvider)
{
    /// <summary>
    /// Gets the places in the configuration file of keys that name no setting, such as <c>site.gridMeters[0].isInvertd</c>. They make the
    /// configuration invalid. Without the keys at the top level of the file, which are not known. Empty for a manager that was not read from a file.
    /// </summary>
    public IReadOnlyList<string> GetIgnoredSettings() => IgnoredSettings.Find(manager);

    /// <summary>
    /// Removes the settings of <see cref="GetIgnoredSettings"/>, so that saving writes a configuration without them.
    /// </summary>
    public void DiscardIgnoredSettings() => IgnoredSettings.Remove(manager);

    /// <summary>
    /// Checks settings as the manager does before it uses them, without changing anything.
    /// </summary>
    /// <param name="configure">Sets the settings on a manager that has none yet. Their paths are resolved as if the edited manager had them.</param>
    /// <returns>
    /// The first problem, or null for valid settings. A path that leads nowhere is no problem, because its device can still be loading.
    /// </returns>
    public string? FindError(Action<EnergyManager> configure)
    {
        using var candidate = new EnergyManager(pathResolver, timeProvider, applicationLifetime: null, NullLogger<EnergyManager>.Instance);
        configure(candidate);
        try
        {
            new SimulationSetupBuilder(candidate, new RecordedPaths(pathResolver, manager), timeProvider.LocalTimeZone).Build(timeProvider.GetUtcNow());
            return null;
        }
        catch (EnergyConfigurationException exception)
        {
            return exception.Message;
        }
    }
}
