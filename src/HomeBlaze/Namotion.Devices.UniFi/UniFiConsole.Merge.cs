using System.Net;
using Microsoft.Extensions.Logging;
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

        // Before anything is written, so a snapshot that is rejected changes nothing.
        EnsureUniqueKeys(snapshot);

        // The owning collections first, so that a subject has its parent before another collection shares it. A subject
        // an owner drops is not in the shared collections computed from the owners afterwards.
        var networkInfos = IndexNetworks(snapshot.Networks);
        var networks = SyncOwned(Networks, snapshot.Networks, networkInfos, static info => info.Id, static info => new UniFiNetwork(info.Id),
            static (network, info, _) => network.Update(info), StringComparer.Ordinal);
        if (!ReferenceEquals(Networks, networks))
        {
            Networks = networks;
        }

        var wifiNetworks = SyncOwned(WifiNetworks, snapshot.WifiNetworks, networkInfos, static info => info.Id, static info => new UniFiWifiNetwork(info.Id),
            static (wifiNetwork, info, infos) => wifiNetwork.Update(info, FindNetwork(infos, info.NetworkId)), StringComparer.Ordinal);
        if (!ReferenceEquals(WifiNetworks, wifiNetworks))
        {
            WifiNetworks = wifiNetworks;
        }

        var devices = SyncOwned(Devices, snapshot.Devices, networkInfos, static info => info.MacAddress, static info => new UniFiDevice(info.MacAddress),
            static (device, info, _) => device.Update(info), StringComparer.Ordinal);
        if (!ReferenceEquals(Devices, devices))
        {
            Devices = devices;
        }

        var devicesByApiId = new Dictionary<string, UniFiDevice>(Devices.Count, StringComparer.Ordinal);
        foreach (var device in Devices.Values)
        {
            if (device.ApiId is { } apiId)
            {
                devicesByApiId[apiId] = device;
            }
        }

        var servingWifiNetworks = IndexServingWifiNetworks(snapshot.WifiNetworks);
        var isKnownClientsChanged = ApplyClients(snapshot, now, devicesByApiId, servingWifiNetworks);
        ApplyDeviceChildren(snapshot.Devices);
        ApplySharedCollections(devicesByApiId, servingWifiNetworks);

        ApplicationVersion = snapshot.ApplicationVersion;
        RemoteClientCount = snapshot.RemoteClientCount;
        MacAddress = FindGatewayMacAddress();
        LastUpdated = now;

        _isKnownClientsDirty |= isKnownClientsChanged;
        if (_isKnownClientsDirty || _lastKnownClientsSave is not { } lastSave || now - lastSave >= KnownClientsRefreshInterval)
        {
            SaveKnownClients();
        }
    }

    /// <summary>
    /// A client the snapshot no longer lists stays and is marked absent, until it has been unseen for
    /// <see cref="ForgetClientsAfterDays"/> days.
    /// </summary>
    /// <returns>Whether a client appeared, left or was dropped, which changes what the known client file holds.</returns>
    private bool ApplyClients(UniFiSnapshot snapshot, DateTimeOffset now, Dictionary<string, UniFiDevice> devicesByApiId, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks)
    {
        var current = Clients;
        var listed = new HashSet<string>(snapshot.Clients.Count, StringComparer.Ordinal);
        Dictionary<string, UniFiClient>? next = null;
        var isChanged = false;

        foreach (var info in snapshot.Clients)
        {
            var macAddress = info.MacAddress;
            listed.Add(macAddress);

            if (!current.TryGetValue(macAddress, out var client))
            {
                client = new UniFiClient(macAddress);
                next ??= new Dictionary<string, UniFiClient>(current, StringComparer.Ordinal);
                next[macAddress] = client;
                isChanged = true;
            }

            UniFiDevice? uplink = null;
            if (info.UplinkDeviceId is { } uplinkId)
            {
                devicesByApiId.TryGetValue(uplinkId, out uplink);
            }

            var network = FindClientNetwork(info.IpAddress, snapshot.Networks);
            client.Update(info, now, uplink, network, FindWifiNetworkName(network, servingWifiNetworks));
        }

        isChanged |= DepartUnlistedClients(current, listed, now, ref next);

        if (next is not null)
        {
            Clients = next;
        }

        return isChanged;
    }

    /// <returns>Whether a client left or was dropped.</returns>
    private static bool DepartUnlistedClients(Dictionary<string, UniFiClient> current, HashSet<string> listed, DateTimeOffset now, ref Dictionary<string, UniFiClient>? next)
    {
        var isChanged = false;
        var forgetBefore = now - TimeSpan.FromDays(ForgetClientsAfterDays);
        foreach (var (macAddress, client) in current)
        {
            if (listed.Contains(macAddress))
            {
                continue;
            }

            if (client.LastSeen is { } lastSeen && lastSeen < forgetBefore)
            {
                next ??= new Dictionary<string, UniFiClient>(current, StringComparer.Ordinal);
                next.Remove(macAddress);
                isChanged = true;
            }
            else if (client.IsPresent != false)
            {
                // A restored client has no presence yet: it is not a change of the file.
                isChanged |= client.IsPresent == true;
                client.Depart();
            }
        }

        return isChanged;
    }

    /// <summary>
    /// Adds the clients of the known client file that the console does not hold yet, each with unknown presence until
    /// the next applied poll. Called once, by the polling loop, when the store is created or set.
    /// </summary>
    internal void RestoreKnownClients(KnownClientFile file)
    {
        Dictionary<string, UniFiClient>? next = null;
        foreach (var known in file.Clients)
        {
            if (known is null || MacAddresses.Normalize(known.MacAddress) is not { } macAddress || Clients.ContainsKey(macAddress) || next?.ContainsKey(macAddress) == true)
            {
                continue;
            }

            next ??= new Dictionary<string, UniFiClient>(Clients, StringComparer.Ordinal);
            next[macAddress] = new UniFiClient(macAddress) { Name = known.Name, LastSeen = known.LastSeen };
        }

        if (next is not null)
        {
            Clients = next;
        }

        _lastKnownClientsSave = TimeProvider.GetUtcNow();
    }

    /// <summary>
    /// Writes the known client file now. Does nothing without a <see cref="KnownClientStore"/>. A write that fails is
    /// logged once per run of failures and retried by the next snapshot; it never fails the caller.
    /// </summary>
    internal void SaveKnownClients()
    {
        if (KnownClientStore is not { } store)
        {
            return;
        }

        var known = new List<KnownClient>(Clients.Count);
        foreach (var (macAddress, client) in Clients)
        {
            if (client.LastSeen is { } lastSeen)
            {
                known.Add(new KnownClient(macAddress, client.Name, lastSeen));
            }
        }

        try
        {
            store.Save(new KnownClientFile(SiteId, known));
        }
        catch (Exception exception)
        {
            // The clients are only remembered for the next start, so a store failure must not fail the poll.
            _isKnownClientsDirty = true;
            if (!_isKnownClientsSaveFailureLogged)
            {
                _isKnownClientsSaveFailureLogged = true;
                LogKnownClientsSaveFailure(exception);
            }

            return;
        }

        _isKnownClientsDirty = false;
        _isKnownClientsSaveFailureLogged = false;
        _lastKnownClientsSave = TimeProvider.GetUtcNow();
    }

    private void LogKnownClientsSaveFailure(Exception exception)
    {
        if (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "UniFi console {HostAddress}: saving the known clients failed; retrying with the next poll.", HostAddress);
        }
        else
        {
            _logger.LogError(exception, "UniFi console {HostAddress}: the known client store failed; retrying with the next poll.", HostAddress);
        }
    }

    private void ApplyDeviceChildren(IReadOnlyList<DeviceInfo> infos)
    {
        foreach (var info in infos)
        {
            var device = Devices[info.MacAddress];
            var ports = SyncOwned(device.Ports, info.Ports, 0, static port => port.Index, static port => new UniFiPort(port.Index),
                static (port, portInfo, _) => port.Update(portInfo), null);
            if (!ReferenceEquals(device.Ports, ports))
            {
                device.Ports = ports;
            }

            var radios = SyncOwned(device.Radios, info.Radios, 0, static radio => radio.Key, static radio => new UniFiRadio(radio.Key),
                static (radio, radioInfo, _) => radio.Update(radioInfo), StringComparer.Ordinal);
            if (!ReferenceEquals(device.Radios, radios))
            {
                device.Radios = radios;
            }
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
            ApplyDeviceSharedCollections(device, devicesByApiId, clientsByDevice, devicesByUplink);
        }

        foreach (var (networkId, network) in Networks)
        {
            var clients = Share(network.Clients, clientsByNetwork.GetValueOrDefault(networkId), static client => client.MacAddress);
            if (!ReferenceEquals(network.Clients, clients))
            {
                network.Clients = clients;
            }
        }

        ApplyNetworkWifiNetworks(servingWifiNetworks);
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
        var sharedClients = Share(device.Clients, clients, static client => client.MacAddress);
        if (!ReferenceEquals(device.Clients, sharedClients))
        {
            device.Clients = sharedClients;
        }

        var sharedDevices = Share(device.ConnectedDevices, connectedDevices, static child => child.MacAddress);
        if (!ReferenceEquals(device.ConnectedDevices, sharedDevices))
        {
            device.ConnectedDevices = sharedDevices;
        }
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

            var shared = Share(network.WifiNetworks, members, static wifiNetwork => wifiNetwork.Id);
            if (!ReferenceEquals(network.WifiNetworks, shared))
            {
                network.WifiNetworks = shared;
            }
        }
    }

    /// <returns>The MAC address of the gateway, null unless exactly one device is a gateway.</returns>
    private string? FindGatewayMacAddress()
    {
        string? macAddress = null;
        foreach (var device in Devices.Values)
        {
            if (device.Kind != UniFiDeviceKind.Gateway)
            {
                continue;
            }

            if (macAddress is not null)
            {
                return null;
            }

            macAddress = device.MacAddress;
        }

        return macAddress;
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
                AddDistinct(indexed, networkId, wifiNetwork);
            }

            foreach (var presharedKeyNetworkId in wifiNetwork.PresharedKeyNetworkIds)
            {
                AddDistinct(indexed, presharedKeyNetworkId, wifiNetwork);
            }
        }

        return indexed;
    }

    private static string? FindWifiNetworkName(NetworkInfo? network, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks) =>
        network is not null && servingWifiNetworks.TryGetValue(network.Id, out var serving) && serving.Count == 1 ? serving[0].Ssid : null;

    /// <summary>
    /// Adds the value unless it is the one added last: values are added one after the other, so that is where a repeat is.
    /// </summary>
    private static void AddDistinct<T>(Dictionary<string, List<T>> groups, string key, T value) where T : class
    {
        if (groups.TryGetValue(key, out var group) && ReferenceEquals(group[^1], value))
        {
            return;
        }

        AddTo(groups, key, value);
    }

    private static void AddTo<T>(Dictionary<string, List<T>> groups, string key, T value)
    {
        if (!groups.TryGetValue(key, out var group))
        {
            groups[key] = group = [];
        }

        group.Add(value);
    }

    /// <summary>
    /// Patches the subjects of the keys that exist and returns <paramref name="current"/> when the keys are unchanged,
    /// otherwise a new dictionary with the existing subjects and new ones for the new keys. The keys of
    /// <paramref name="infos"/> are unique, which <see cref="EnsureUniqueKeys"/> checks. <paramref name="state"/> reaches <paramref name="update"/> so that it needs no capturing delegate.
    /// </summary>
    private static Dictionary<TKey, TSubject> SyncOwned<TKey, TSubject, TInfo, TState>(
        Dictionary<TKey, TSubject> current,
        IReadOnlyList<TInfo> infos,
        TState state,
        Func<TInfo, TKey> getKey,
        Func<TInfo, TSubject> create,
        Action<TSubject, TInfo, TState> update,
        IEqualityComparer<TKey>? comparer)
        where TKey : notnull
    {
        var isChanged = infos.Count != current.Count;
        foreach (var info in infos)
        {
            if (current.TryGetValue(getKey(info), out var subject))
            {
                update(subject, info, state);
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
                update(subject, info, state);
            }

            next[key] = subject;
        }

        return next;
    }

    /// <returns><paramref name="current"/> when it holds exactly <paramref name="members"/>, otherwise a new dictionary of them.</returns>
    private static Dictionary<string, TSubject> Share<TSubject>(Dictionary<string, TSubject> current, List<TSubject>? members, Func<TSubject, string> getKey)
    {
        if (members is null)
        {
            return current.Count == 0 ? current : new Dictionary<string, TSubject>(StringComparer.Ordinal);
        }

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

    /// <exception cref="InvalidOperationException">A collection of the snapshot lists a key twice.</exception>
    private static void EnsureUniqueKeys(UniFiSnapshot snapshot)
    {
        EnsureUnique("networks", null, snapshot.Networks, static info => info.Id, StringComparer.Ordinal);
        EnsureUnique("Wi-Fi networks", null, snapshot.WifiNetworks, static info => info.Id, StringComparer.Ordinal);
        EnsureUnique("devices", null, snapshot.Devices, static info => info.MacAddress, StringComparer.Ordinal);
        EnsureUnique("clients", null, snapshot.Clients, static info => info.MacAddress, StringComparer.Ordinal);
        foreach (var device in snapshot.Devices)
        {
            EnsureUnique("ports of device", device.MacAddress, device.Ports, static info => info.Index, null);
            EnsureUnique("radios of device", device.MacAddress, device.Radios, static info => info.Key, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The message names the collection, followed by the owner when one is given; that label is built only for a duplicate.
    /// </summary>
    private static void EnsureUnique<TInfo, TKey>(string collection, string? owner, IReadOnlyList<TInfo> infos, Func<TInfo, TKey> getKey, IEqualityComparer<TKey>? comparer)
        where TKey : notnull
    {
        if (infos.Count < 2)
        {
            return;
        }

        var keys = new HashSet<TKey>(infos.Count, comparer);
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
