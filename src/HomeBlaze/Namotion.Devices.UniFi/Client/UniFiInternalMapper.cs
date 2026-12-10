using System.Globalization;
using Namotion.Devices.Networking;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Maps the values of the internal API that the snapshot carries.
/// </summary>
internal static class UniFiInternalMapper
{
    /// <returns>The items by normalized MAC address, the first one for a repeated address; items without a valid
    /// MAC address are left out. Null when <paramref name="items"/> is null.</returns>
    internal static Dictionary<string, T>? IndexByMacAddress<T>(T[]? items, Func<T, string?> getMacAddress)
    {
        if (items is null)
        {
            return null;
        }

        var indexed = new Dictionary<string, T>(items.Length, StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (MacAddresses.Normalize(getMacAddress(item)) is { } macAddress)
            {
                indexed.TryAdd(macAddress, item);
            }
        }

        return indexed;
    }

    /// <returns>The temperature in degrees Celsius, null when the device has no sensor or is not listed.</returns>
    internal static decimal? GetTemperature(UniFiInternalDevice? device) =>
        device?.HasTemperature == true ? device.Temperature : null;

    /// <returns>The firmware version an update installs, null when none is available or the device is not listed.</returns>
    internal static string? GetAvailableFirmwareVersion(UniFiInternalDevice? device) =>
        device?.IsUpgradable == true && !string.IsNullOrEmpty(device.UpgradeFirmwareVersion) ? device.UpgradeFirmwareVersion : null;

    /// <returns>The PoE power in watts by port index, the first one for a repeated index; null when the device is not listed.</returns>
    internal static Dictionary<int, decimal?>? GetPoEPowers(UniFiInternalDevice? device)
    {
        if (device is null)
        {
            return null;
        }

        var powers = new Dictionary<int, decimal?>(device.Ports?.Length ?? 0);
        foreach (var port in device.Ports ?? [])
        {
            if (port.Index is { } index)
            {
                powers.TryAdd(index, ParsePower(port.PoEPower));
            }
        }

        return powers;
    }

    /// <returns>The watts of a value such as <c>8.73</c>, null when it is missing or not a number.</returns>
    private static decimal? ParsePower(string? value) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var watts) ? watts : null;
}
