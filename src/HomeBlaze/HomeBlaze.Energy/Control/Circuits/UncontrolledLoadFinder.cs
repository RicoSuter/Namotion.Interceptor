using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Circuits;

/// <summary>
/// Finds the configured loads in circuits that the manager does not limit now.
/// </summary>
internal static class UncontrolledLoadFinder
{
    /// <summary>
    /// Finds the loads. Those whose power is not known are left out, also when the library of their device throws.
    /// </summary>
    /// <param name="manager">The manager, whose configuration can be invalid.</param>
    /// <param name="overview">The devices that it owns. It limits no others.</param>
    public static IEnumerable<UncontrolledLoad> Find(EnergyManager manager, LoadOverview overview)
    {
        foreach (var (name, settings) in manager.Loads)
        {
            if (string.IsNullOrWhiteSpace(settings?.Circuit) || settings.FindDevice() is null)
            {
                continue;
            }

            var managed = overview.Find(name, settings);
            if ((managed is null || LoadControlStateRule.IsUncontrolled(managed)) && FindPowerModel(settings, managed) is { } model)
            {
                yield return new UncontrolledLoad(settings.Circuit, settings is ChargerLoad, model.Phases, model.MaximumPower);
            }
        }
    }

    private static LoadPowerModel? FindPowerModel(FlexibleLoadAdapter settings, ManagedLoad? managed)
    {
        try
        {
            return settings.FindLoad().GetOwnPowerModel(managed?.Controller.Changes ?? LoadChanges.None);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
