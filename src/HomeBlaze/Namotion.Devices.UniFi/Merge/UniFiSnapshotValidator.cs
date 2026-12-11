using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Merge;

/// <summary>
/// Rejects a snapshot that <see cref="UniFiSnapshotMerger"/> cannot write unambiguously.
/// </summary>
internal static class UniFiSnapshotValidator
{
    /// <exception cref="InvalidOperationException">A collection of the snapshot lists a key twice.</exception>
    public static void EnsureUniqueKeys(UniFiSnapshot snapshot)
    {
        EnsureUnique("networks", null, snapshot.Networks, static info => info.Id);
        EnsureUnique("Wi-Fi networks", null, snapshot.WifiNetworks, static info => info.Id);
        EnsureUnique("devices", null, snapshot.Devices, static info => info.MacAddress);
        EnsureUnique("clients", null, snapshot.Clients, static info => info.MacAddress);
        foreach (var device in snapshot.Devices)
        {
            EnsureUnique("ports of device", device.MacAddress, device.Ports, static info => info.Index);
            EnsureUnique("radios of device", device.MacAddress, device.Radios, static info => info.Key);
        }
    }

    /// <summary>
    /// The message names the collection, followed by the owner when one is given; that label is built only for a duplicate.
    /// </summary>
    private static void EnsureUnique<TInfo, TKey>(string collection, string? owner, IReadOnlyList<TInfo> infos, Func<TInfo, TKey> getKey)
        where TKey : notnull
    {
        if (infos.Count < 2)
        {
            return;
        }

        var keys = new HashSet<TKey>(infos.Count);
        foreach (var info in infos)
        {
            var key = getKey(info);
            if (!keys.Add(key))
            {
                var label = owner is null ? collection : $"{collection} {owner}";
                throw new InvalidOperationException($"The snapshot lists the key '{key}' more than once in the {label}.");
            }
        }
    }
}
