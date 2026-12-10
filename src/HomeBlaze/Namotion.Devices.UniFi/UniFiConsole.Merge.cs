using System.Net;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi;

public partial class UniFiConsole
{
    /// <summary>
    /// Writes one poll onto the subjects. Existing subjects are patched in place, and a collection is replaced only
    /// when its members change; a collection instance a property holds is never modified. Called by the polling loop only.
    /// </summary>
    internal void ApplySnapshot(UniFiSnapshot snapshot)
    {
        var now = TimeProvider.GetUtcNow();

        // The owning collections first, so that a subject has its parent before another collection shares it. A subject
        // an owner drops is not in the shared collections computed from the owners afterwards.
        var networkInfos = IndexNetworks(snapshot.Networks);
        SetIfReplaced(Networks, SyncOwned(Networks, snapshot.Networks, static info => info.Id, static info => new UniFiNetwork(info.Id),
            static (network, info) => network.Update(info), StringComparer.Ordinal), value => Networks = value);

        SetIfReplaced(WifiNetworks, SyncOwned(WifiNetworks, snapshot.WifiNetworks, static info => info.Id, static info => new UniFiWifiNetwork(info.Id),
            (wifiNetwork, info) => wifiNetwork.Update(info, FindNetwork(networkInfos, info.NetworkId)), StringComparer.Ordinal), value => WifiNetworks = value);

        SetIfReplaced(Devices, SyncOwned(Devices, snapshot.Devices, static info => MacAddresses.Normalize(info.MacAddress)!, static info => new UniFiDevice(MacAddresses.Normalize(info.MacAddress)!),
            static (device, info) => device.Update(info), StringComparer.Ordinal), value => Devices = value);

        var devicesByApiId = new Dictionary<string, UniFiDevice>(Devices.Count, StringComparer.Ordinal);
        foreach (var device in Devices.Values)
        {
            if (device.ApiId is { } apiId)
            {
                devicesByApiId[apiId] = device;
            }
        }

        var servingWifiNetworks = IndexServingWifiNetworks(snapshot.WifiNetworks);
        ApplyClients(snapshot, now, devicesByApiId, servingWifiNetworks);
        ApplyDeviceChildren(snapshot.Devices);
        ApplySharedCollections(devicesByApiId, servingWifiNetworks);

        ApplicationVersion = snapshot.ApplicationVersion;
        RemoteClientCount = snapshot.RemoteClientCount;
        MacAddress = FindGatewayMacAddress();
        LastUpdated = now;
    }

    /// <summary>
    /// A client the snapshot no longer lists stays and is marked absent; it is not removed.
    /// </summary>
    private void ApplyClients(UniFiSnapshot snapshot, DateTimeOffset now, Dictionary<string, UniFiDevice> devicesByApiId, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks)
    {
        var current = Clients;
        var listed = new HashSet<string>(snapshot.Clients.Count, StringComparer.Ordinal);
        Dictionary<string, UniFiClient>? next = null;

        foreach (var info in snapshot.Clients)
        {
            var macAddress = MacAddresses.Normalize(info.MacAddress)!;
            listed.Add(macAddress);

            if (!current.TryGetValue(macAddress, out var client))
            {
                client = new UniFiClient(macAddress);
                next ??= new Dictionary<string, UniFiClient>(current, StringComparer.Ordinal);
                next[macAddress] = client;
            }

            UniFiDevice? uplink = null;
            if (info.UplinkDeviceId is { } uplinkId)
            {
                devicesByApiId.TryGetValue(uplinkId, out uplink);
            }

            var network = FindClientNetwork(info.IpAddress, snapshot.Networks);
            client.Update(info, now, uplink, network, FindWifiNetworkName(network, servingWifiNetworks));
        }

        foreach (var (macAddress, client) in current)
        {
            if (!listed.Contains(macAddress) && client.IsPresent != false)
            {
                client.Depart();
            }
        }

        if (next is not null)
        {
            Clients = next;
        }
    }

    private void ApplyDeviceChildren(IReadOnlyList<DeviceInfo> infos)
    {
        foreach (var info in infos)
        {
            var device = Devices[MacAddresses.Normalize(info.MacAddress)!];
            SetIfReplaced(device.Ports, SyncOwned(device.Ports, info.Ports, static port => port.Index, static port => new UniFiPort(port.Index),
                static (port, portInfo) => port.Update(portInfo), null), value => device.Ports = value);
            SetIfReplaced(device.Radios, SyncOwned(device.Radios, info.Radios, static radio => radio.Band, static radio => new UniFiRadio(radio.Band),
                static (radio, radioInfo) => radio.Update(radioInfo), StringComparer.Ordinal), value => device.Radios = value);
        }
    }

    private void ApplySharedCollections(Dictionary<string, UniFiDevice> devicesByApiId, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks)
    {
        var clientsByDevice = new Dictionary<string, List<UniFiClient>>(StringComparer.Ordinal);
        var clientsByNetwork = new Dictionary<string, List<UniFiClient>>(StringComparer.Ordinal);
        foreach (var client in Clients.Values)
        {
            if (client.IsPresent == true)
            {
                GroupIfKnown(clientsByDevice, client.UplinkApiId, devicesByApiId, client);
                GroupIfKnown(clientsByNetwork, client.NetworkId, Networks, client);
            }
        }

        var devicesByUplink = new Dictionary<string, List<UniFiDevice>>(StringComparer.Ordinal);
        foreach (var device in Devices.Values)
        {
            GroupIfKnown(devicesByUplink, device.UplinkApiId, devicesByApiId, device);
        }

        foreach (var device in Devices.Values)
        {
            ApplyDeviceSharedCollections(device, clientsByDevice, devicesByUplink);
        }

        foreach (var (networkId, network) in Networks)
        {
            SetIfReplaced(network.Clients, Share(network.Clients, clientsByNetwork.GetValueOrDefault(networkId), static client => client.MacAddress), value => network.Clients = value);
        }

        ApplyNetworkWifiNetworks(servingWifiNetworks);
    }

    private static void ApplyDeviceSharedCollections(UniFiDevice device, Dictionary<string, List<UniFiClient>> clientsByDevice, Dictionary<string, List<UniFiDevice>> devicesByUplink)
    {
        var apiId = device.ApiId;
        var clients = apiId is null ? null : clientsByDevice.GetValueOrDefault(apiId);
        var connectedDevices = apiId is null ? null : devicesByUplink.GetValueOrDefault(apiId);
        SetIfReplaced(device.Clients, Share(device.Clients, clients, static client => client.MacAddress), value => device.Clients = value);
        SetIfReplaced(device.ConnectedDevices, Share(device.ConnectedDevices, connectedDevices, static child => child.MacAddress), value => device.ConnectedDevices = value);
    }

    /// <summary>
    /// Adds the value to the group of the key when the key is not null and an owner still holds a subject for it.
    /// </summary>
    private static void GroupIfKnown<TOwned, TValue>(Dictionary<string, List<TValue>> groups, string? key, Dictionary<string, TOwned> owners, TValue value)
    {
        if (key is not null && owners.ContainsKey(key))
        {
            AddTo(groups, key, value);
        }
    }

    private void ApplyNetworkWifiNetworks(Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks)
    {
        foreach (var (networkId, network) in Networks)
        {
            List<UniFiWifiNetwork>? members = null;
            if (servingWifiNetworks.TryGetValue(networkId, out var serving))
            {
                foreach (var info in serving)
                {
                    if (WifiNetworks.TryGetValue(info.Id, out var wifiNetwork))
                    {
                        (members ??= []).Add(wifiNetwork);
                    }
                }
            }

            SetIfReplaced(network.WifiNetworks, Share(network.WifiNetworks, members, static wifiNetwork => wifiNetwork.Id), value => network.WifiNetworks = value);
        }
    }

    private string? FindGatewayMacAddress()
    {
        foreach (var device in Devices.Values)
        {
            if (device.Kind == UniFiDeviceKind.Gateway)
            {
                return device.MacAddress;
            }
        }

        return null;
    }

    private static Dictionary<string, NetworkInfo> IndexNetworks(IReadOnlyList<NetworkInfo> networks)
    {
        var indexed = new Dictionary<string, NetworkInfo>(networks.Count, StringComparer.Ordinal);
        foreach (var network in networks)
        {
            indexed[network.Id] = network;
        }

        return indexed;
    }

    private static NetworkInfo? FindNetwork(Dictionary<string, NetworkInfo> networks, string? networkId) =>
        networkId is not null && networks.TryGetValue(networkId, out var network) ? network : null;

    /// <returns>The network whose subnet contains the address, null when none or several do.</returns>
    private static NetworkInfo? FindClientNetwork(string? ipAddress, IReadOnlyList<NetworkInfo> networks)
    {
        if (ipAddress is null || !IPAddress.TryParse(ipAddress, out var address))
        {
            return null;
        }

        NetworkInfo? match = null;
        foreach (var network in networks)
        {
            if (network.Subnet is not { } subnet || !subnet.Contains(address))
            {
                continue;
            }

            if (match is not null)
            {
                return null;
            }

            match = network;
        }

        return match;
    }

    /// <returns>The enabled Wi-Fi networks by the id of every network they serve: the one they join clients to and
    /// those of their preshared keys.</returns>
    private static Dictionary<string, List<WifiNetworkInfo>> IndexServingWifiNetworks(IReadOnlyList<WifiNetworkInfo> wifiNetworks)
    {
        var indexed = new Dictionary<string, List<WifiNetworkInfo>>(StringComparer.Ordinal);
        foreach (var wifiNetwork in wifiNetworks)
        {
            if (!wifiNetwork.IsEnabled)
            {
                continue;
            }

            if (wifiNetwork.NetworkId is { } networkId)
            {
                AddTo(indexed, networkId, wifiNetwork);
            }

            foreach (var presharedKeyNetworkId in wifiNetwork.PresharedKeyNetworkIds)
            {
                if (presharedKeyNetworkId != wifiNetwork.NetworkId)
                {
                    AddTo(indexed, presharedKeyNetworkId, wifiNetwork);
                }
            }
        }

        return indexed;
    }

    private static string? FindWifiNetworkName(NetworkInfo? network, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks) =>
        network is not null && servingWifiNetworks.TryGetValue(network.Id, out var serving) && serving.Count == 1 ? serving[0].Ssid : null;

    private static void AddTo<T>(Dictionary<string, List<T>> groups, string key, T value)
    {
        if (!groups.TryGetValue(key, out var group))
        {
            groups[key] = group = [];
        }

        group.Add(value);
    }

    private static void SetIfReplaced<TKey, TValue>(Dictionary<TKey, TValue> current, Dictionary<TKey, TValue> next, Action<Dictionary<TKey, TValue>> assign)
        where TKey : notnull
    {
        if (!ReferenceEquals(current, next))
        {
            assign(next);
        }
    }

    /// <summary>
    /// Patches the subjects of the keys that exist and returns <paramref name="current"/> when the keys are unchanged,
    /// otherwise a new dictionary with the existing subjects and new ones for the new keys. The keys of
    /// <paramref name="infos"/> are unique.
    /// </summary>
    private static Dictionary<TKey, TSubject> SyncOwned<TKey, TSubject, TInfo>(
        Dictionary<TKey, TSubject> current,
        IReadOnlyList<TInfo> infos,
        Func<TInfo, TKey> getKey,
        Func<TInfo, TSubject> create,
        Action<TSubject, TInfo> update,
        IEqualityComparer<TKey>? comparer)
        where TKey : notnull
    {
        var isChanged = infos.Count != current.Count;
        foreach (var info in infos)
        {
            if (current.TryGetValue(getKey(info), out var subject))
            {
                update(subject, info);
            }
            else
            {
                isChanged = true;
            }
        }

        if (!isChanged)
        {
            return current;
        }

        var next = new Dictionary<TKey, TSubject>(infos.Count, comparer);
        foreach (var info in infos)
        {
            var key = getKey(info);
            if (!current.TryGetValue(key, out var subject))
            {
                subject = create(info);
                update(subject, info);
            }

            next[key] = subject;
        }

        return next;
    }

    /// <returns><paramref name="current"/> when it holds exactly <paramref name="members"/>, otherwise a new dictionary of them.</returns>
    private static Dictionary<string, TSubject> Share<TSubject>(Dictionary<string, TSubject> current, List<TSubject>? members, Func<TSubject, string> getKey)
    {
        members ??= [];
        if (HasSameMembers(current, members, getKey))
        {
            return current;
        }

        var next = new Dictionary<string, TSubject>(members.Count, StringComparer.Ordinal);
        foreach (var member in members)
        {
            next[getKey(member)] = member;
        }

        return next;
    }

    private static bool HasSameMembers<TSubject>(Dictionary<string, TSubject> current, List<TSubject> members, Func<TSubject, string> getKey)
    {
        if (current.Count != members.Count)
        {
            return false;
        }

        foreach (var member in members)
        {
            if (!current.TryGetValue(getKey(member), out var existing) || !ReferenceEquals(existing, member))
            {
                return false;
            }
        }

        return true;
    }
}
