namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>Whether texts about a house battery make sense for an energy manager.</summary>
internal static class HouseBattery
{
    /// <summary>Whether the house has a battery, or had one in the shown results, which can be from before a change of the settings.</summary>
    public static bool Exists(EnergyManager manager) =>
        manager.Site.Batteries.Length > 0 || manager.Comparison?.BatteryValue is not (null or 0m);
}
