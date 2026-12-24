using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Merge;

/// <summary>
/// Writes the collections of a <see cref="UniFiConsole"/>'s subjects that share subjects another collection owns: the
/// uplink, clients and connected devices of a device, and the clients and Wi-Fi networks of a network. Called by
/// <see cref="UniFiSnapshotMerger"/> after the owning collections are written.
/// </summary>
internal static class UniFiSharedCollectionMerger
{
    public static void Apply(UniFiConsole console, Dictionary<string, UniFiDevice> devicesByApiId, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks)
    {
        var clientsByDevice = new Dictionary<string, List<UniFiClient>>(StringComparer.Ordinal);
        var clientsByNetwork = new Dictionary<string, List<UniFiClient>>(StringComparer.Ordinal);
        foreach (var client in console.Clients.Values)
        {
            if (client.IsPresent == true)
            {
                GroupIfKnown(clientsByDevice, client.UplinkApiId, devicesByApiId, client);
                GroupIfKnown(clientsByNetwork, client.NetworkId, console.Networks, client);
            }
        }

        var devicesByUplink = GroupDevicesByUplink(console, devicesByApiId);

        // The connected devices that leave are removed from every device before any are added: each intermediate state
        // is then part of the old or of the new tree, so a reader on another thread never sees two devices below each other.
        foreach (var device in console.Devices.Values)
        {
            ApplyDeviceSharedCollections(device, devicesByApiId, clientsByDevice, devicesByUplink);
        }

        foreach (var device in console.Devices.Values)
        {
            AddConnectedDevices(device, devicesByUplink);
        }

        foreach (var (networkId, network) in console.Networks)
        {
            var clients = SubjectCollections.Share(network.Clients, clientsByNetwork.GetValueOrDefault(networkId), static client => client.MacAddress);
            if (!ReferenceEquals(network.Clients, clients))
            {
                network.Clients = clients;
            }
        }

        ApplyNetworkWifiNetworks(console, servingWifiNetworks);
    }

    /// <summary>
    /// Groups the devices by the device they use as their uplink, leaving out a device that is on its uplink's own
    /// uplink chain, so <see cref="UniFiDevice.Devices"/> never forms a cycle, whatever the uplinks report.
    /// </summary>
    private static Dictionary<string, List<UniFiDevice>> GroupDevicesByUplink(UniFiConsole console, Dictionary<string, UniFiDevice> devicesByApiId)
    {
        var devicesByUplink = new Dictionary<string, List<UniFiDevice>>(StringComparer.Ordinal);
        foreach (var device in console.Devices.Values)
        {
            if (device.UplinkApiId is { } uplinkId &&
                devicesByApiId.TryGetValue(uplinkId, out var uplink) &&
                !IsOnUplinkChain(device, uplink, devicesByApiId))
            {
                SubjectCollections.AddTo(devicesByUplink, uplinkId, device);
            }
        }

        return devicesByUplink;
    }

    private static void AddConnectedDevices(UniFiDevice device, Dictionary<string, List<UniFiDevice>> devicesByUplink)
    {
        var connectedDevices = device.ApiId is { } apiId ? devicesByUplink.GetValueOrDefault(apiId) : null;
        var sharedDevices = SubjectCollections.Share(device.Devices, connectedDevices, static child => child.MacAddress);
        if (!ReferenceEquals(device.Devices, sharedDevices))
        {
            device.Devices = sharedDevices;
        }
    }

    private static void ApplyDeviceSharedCollections(
        UniFiDevice device,
        Dictionary<string, UniFiDevice> devicesByApiId,
        Dictionary<string, List<UniFiClient>> clientsByDevice,
        Dictionary<string, List<UniFiDevice>> devicesByUplink)
    {
        device.UpdateUplink(device.UplinkApiId is { } uplinkId ? devicesByApiId.GetValueOrDefault(uplinkId) : null);

        var apiId = device.ApiId;
        var clients = apiId is null ? null : clientsByDevice.GetValueOrDefault(apiId);
        var connectedDevices = apiId is null ? null : devicesByUplink.GetValueOrDefault(apiId);
        var sharedClients = SubjectCollections.Share(device.Clients, clients, static client => client.MacAddress);
        if (!ReferenceEquals(device.Clients, sharedClients))
        {
            device.Clients = sharedClients;
        }

        var retainedDevices = SubjectCollections.Retain(device.Devices, connectedDevices);
        if (!ReferenceEquals(device.Devices, retainedDevices))
        {
            device.Devices = retainedDevices;
        }
    }

    /// <returns>Whether <paramref name="device"/> is <paramref name="start"/> or a device on its uplink chain.</returns>
    private static bool IsOnUplinkChain(UniFiDevice device, UniFiDevice start, Dictionary<string, UniFiDevice> devicesByApiId)
    {
        var current = start;
        // A chain that loops without reaching the device visits no more than every device once before it repeats.
        for (var step = 0; step <= devicesByApiId.Count; step++)
        {
            if (ReferenceEquals(current, device))
            {
                return true;
            }

            if (current.UplinkApiId is not { } uplinkId || !devicesByApiId.TryGetValue(uplinkId, out var next))
            {
                return false;
            }

            current = next;
        }

        return false;
    }

    /// <summary>
    /// Adds the value to the group of the key when the key is not null and an owner still holds a subject for it.
    /// </summary>
    private static void GroupIfKnown<TOwned, TValue>(Dictionary<string, List<TValue>> groups, string? key, Dictionary<string, TOwned> owners, TValue value)
    {
        if (key is not null && owners.ContainsKey(key))
        {
            SubjectCollections.AddTo(groups, key, value);
        }
    }

    private static void ApplyNetworkWifiNetworks(UniFiConsole console, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks)
    {
        foreach (var (networkId, network) in console.Networks)
        {
            List<UniFiWifiNetwork>? members = null;
            if (servingWifiNetworks.TryGetValue(networkId, out var serving))
            {
                foreach (var info in serving)
                {
                    if (console.WifiNetworks.TryGetValue(info.Id, out var wifiNetwork))
                    {
                        (members ??= []).Add(wifiNetwork);
                    }
                }
            }

            var shared = SubjectCollections.Share(network.WifiNetworks, members, static wifiNetwork => wifiNetwork.Id);
            if (!ReferenceEquals(network.WifiNetworks, shared))
            {
                network.WifiNetworks = shared;
            }
        }
    }
}
