using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// Creates entries for devices that are only given back, because their own entry was removed or leads to another device.
/// </summary>
internal static class HandBackLoads
{
    /// <summary>
    /// Creates an entry that is not part of the configuration. It has no path while the device is missing.
    /// </summary>
    /// <param name="manager">The manager that gives the device back.</param>
    /// <param name="saved">What is known about the device.</param>
    public static FlexibleLoadAdapter Create(EnergyManager manager, SavedLoad saved)
    {
        var path = new DeviceFinder(manager).FindPath(saved);
        var settings = new ChargerLoad { ChargerPath = path, ReportingDelay = saved.ReportingDelay };
        settings.BindTo(manager);
        return settings;
    }

    /// <summary>
    /// Finds the load of a device, whether it is still configured or only given back, or null while the device is missing.
    /// </summary>
    public static ISteeredLoad? FindLoad(EnergyManager manager, ManagedLoad load)
    {
        if (load.Setup is { } setup)
        {
            return setup.Load;
        }

        var settings = Create(manager, load.Controller.Saved);
        return settings.FindDevice() is null ? null : settings.FindLoad();
    }
}
