using HomeBlaze.Abstractions.Networking;
using Namotion.Devices.UniFi.Client.Internal;

namespace Namotion.Devices.UniFi.Client.Mapping;

/// <summary>
/// Maps the values of the internal API that the snapshot carries.
/// </summary>
internal static class UniFiInternalMapper
{
    /// <returns>The items by normalized MAC address, the first one for a repeated address; null items and items without
    /// a valid MAC address are left out. Null when <paramref name="items"/> is null.</returns>
    internal static Dictionary<string, T>? IndexByMacAddress<T>(T?[]? items, Func<T, string?> getMacAddress)
        where T : class
    {
        if (items is null)
        {
            return null;
        }

        var indexed = new Dictionary<string, T>(items.Length, StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item is not null && MacAddresses.Normalize(getMacAddress(item)) is { } macAddress)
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

    /// <returns>The PoE power in watts of the port with the index, the first one for a repeated index; null when the
    /// device or the port is not listed.</returns>
    internal static decimal? FindPoEPower(UniFiInternalPort?[]? ports, int index)
    {
        foreach (var port in ports ?? [])
        {
            if (port?.Index == index)
            {
                return port.PoEPower;
            }
        }

        return null;
    }
}
