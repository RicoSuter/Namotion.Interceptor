using HomeBlaze.Energy.Blazor.Editing.Drafts;

namespace HomeBlaze.Energy.Blazor.Editing.Devices.Live;

/// <summary>
/// Finds out from the present powers whether the solar value contains what the house battery charges and discharges, which depends on how the devices
/// are wired.
/// </summary>
internal static class SolarBatteryCheck
{
    // Below these, differences between the times of the readings can count more than the powers. At night a house often needs no more than 200 W.
    private const decimal ClearDischarge = 150m;
    private const decimal ClearDifference = 300m;

    /// <summary>Compares the powers that the devices of a house report now.</summary>
    /// <returns>Null when both is possible or a value is missing or not the one of now.</returns>
    public static SolarBatteryReading? Read(SiteDraft site, DeviceValues values)
    {
        if (Sum(site.GridMeters.Select(meter => (meter.Path, meter.IsInverted)), values) is not { } grid
            || Sum(site.ProductionMeters.Select(meter => (meter.Path, meter.IsInverted)), values) is not { } solar
            || Sum(site.Batteries.Select(battery => (battery.PowerPath, battery.IsInverted)), values) is not { } batteries)
        {
            return null;
        }

        return IsBatteryIncluded(grid, solar, batteries) is { } isIncluded ? new SolarBatteryReading(isIncluded, solar, batteries) : null;
    }

    /// <summary>Whether the devices show now that <see cref="SiteDraft.ProductionIncludesBattery"/> or a direction is wrong.</summary>
    public static bool IsContradicted(SiteDraft site, DeviceValues values) =>
        Read(site, values) is { } reading && reading.IsBatteryIncluded != site.ProductionIncludesBattery;

    /// <param name="grid">The power of the grid in W, above 0 for import.</param>
    /// <param name="solar">The solar value in W, above 0 for production.</param>
    /// <param name="battery">The power of the battery in W, above 0 while it discharges.</param>
    /// <returns>Null when both is possible.</returns>
    public static bool? IsBatteryIncluded(decimal grid, decimal solar, decimal battery)
    {
        // A solar value that contained the discharging battery would be at least as high as its power.
        if (battery >= ClearDischarge && solar < battery / 2m)
        {
            return false;
        }

        // Without the battery in the solar value, the house would have a consumption below 0.
        return battery <= -ClearDifference && solar + grid + battery < -ClearDifference ? true : null;
    }

    private static decimal? Sum(IEnumerable<(string? Path, bool IsInverted)> powers, DeviceValues values)
    {
        var sum = 0m;
        foreach (var (path, isInverted) in powers)
        {
            if (values.Read(path) is not { IsPresent: true, Value: { } power })
            {
                return null;
            }

            sum += isInverted ? -power : power;
        }

        return sum;
    }
}
