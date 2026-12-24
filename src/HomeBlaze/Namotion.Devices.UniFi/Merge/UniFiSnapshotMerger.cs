using System.Net;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Merge;

/// <summary>
/// Writes the polls of a <see cref="UniFiConsole"/> onto it and its subjects. Called by the polling loop only.
/// </summary>
internal sealed class UniFiSnapshotMerger
{
    /// <summary>
    /// Clients the console has not listed for this many days are forgotten.
    /// </summary>
    private const int ForgetClientsAfterDays = 30;

    private readonly UniFiConsole _console;

    public UniFiSnapshotMerger(UniFiConsole console)
    {
        _console = console;
    }

    /// <summary>
    /// Writes one poll onto the subjects. Existing subjects are patched in place, and a collection is replaced only
    /// when its members change; a collection instance a property holds is never modified. Called by the polling loop only.
    /// </summary>
    public void Apply(UniFiSnapshot snapshot)
    {
        var now = _console.TimeProvider.GetUtcNow();

        // Before anything is written, so a snapshot that is rejected changes nothing.
        UniFiSnapshotValidator.EnsureUniqueKeys(snapshot);

        // The owning collections first, so that a subject has its parent before another collection shares it. A subject
        // an owner drops is not in the shared collections computed from the owners afterwards.
        var networks = SubjectCollections.SyncOwned(_console.Networks, snapshot.Networks, static info => info.Id, static info => new UniFiNetwork(info.Id),
            static (network, info) => network.Update(info));
        if (!ReferenceEquals(_console.Networks, networks))
        {
            _console.Networks = networks;
        }

        var wifiNetworks = SubjectCollections.SyncOwned(_console.WifiNetworks, snapshot.WifiNetworks, static info => info.Id, static info => new UniFiWifiNetwork(info.Id),
            static (wifiNetwork, info) => wifiNetwork.Update(info));
        if (!ReferenceEquals(_console.WifiNetworks, wifiNetworks))
        {
            _console.WifiNetworks = wifiNetworks;
        }

        var devices = SubjectCollections.SyncOwned(_console.Devices, snapshot.Devices, static info => info.MacAddress, static info => new UniFiDevice(info.MacAddress),
            static (device, info) => device.Update(info));
        if (!ReferenceEquals(_console.Devices, devices))
        {
            _console.Devices = devices;
        }

        var devicesByApiId = new Dictionary<string, UniFiDevice>(_console.Devices.Count, StringComparer.Ordinal);
        foreach (var device in _console.Devices.Values)
        {
            if (device.ApiId is { } apiId)
            {
                devicesByApiId[apiId] = device;
            }
        }

        var servingWifiNetworks = IndexServingWifiNetworks(snapshot.WifiNetworks);
        var isKnownClientsChanged = ApplyClients(snapshot, now, devicesByApiId, servingWifiNetworks);
        ApplyDeviceChildren(snapshot.Devices);
        UniFiSharedCollectionMerger.Apply(_console, devicesByApiId, servingWifiNetworks);

        _console.ApplicationVersion = snapshot.ApplicationVersion;
        _console.RemoteClientCount = snapshot.RemoteClientCount;
        _console.MacAddress = FindGatewayMacAddress();
        _console.LastUpdated = now;

        _console.KnownClients.SaveIfDue(isKnownClientsChanged, now);
    }

    /// <summary>
    /// A client the snapshot no longer lists stays and is marked absent, until it has been unseen for
    /// <see cref="ForgetClientsAfterDays"/> days.
    /// </summary>
    /// <returns>Whether a client appeared, left or was dropped, which changes what the known client file holds.</returns>
    private bool ApplyClients(UniFiSnapshot snapshot, DateTimeOffset now, Dictionary<string, UniFiDevice> devicesByApiId, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks)
    {
        var current = _console.Clients;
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
            client.Update(info, now, uplink, network, info.WifiNetworkName ?? FindWifiNetworkName(network, servingWifiNetworks));
        }

        isChanged |= DepartUnlistedClients(current, listed, now, ref next);

        if (next is not null)
        {
            _console.Clients = next;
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

    private void ApplyDeviceChildren(IReadOnlyList<DeviceInfo> infos)
    {
        foreach (var info in infos)
        {
            var device = _console.Devices[info.MacAddress];
            var ports = SubjectCollections.SyncOwned(device.Ports, info.Ports, static port => port.Index, static port => new UniFiPort(port.Index),
                static (port, portInfo) => port.Update(portInfo));
            if (!ReferenceEquals(device.Ports, ports))
            {
                device.Ports = ports;
            }

            var radios = SubjectCollections.SyncOwned(device.Radios, info.Radios, static radio => radio.Key, static radio => new UniFiRadio(radio.Key),
                static (radio, radioInfo) => radio.Update(radioInfo));
            if (!ReferenceEquals(device.Radios, radios))
            {
                device.Radios = radios;
            }
        }
    }

    /// <returns>The MAC address of the gateway, null unless exactly one device is a gateway.</returns>
    private string? FindGatewayMacAddress()
    {
        string? macAddress = null;
        foreach (var device in _console.Devices.Values)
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
                SubjectCollections.AddDistinct(indexed, networkId, wifiNetwork);
            }

            foreach (var presharedKeyNetworkId in wifiNetwork.PresharedKeyNetworkIds)
            {
                SubjectCollections.AddDistinct(indexed, presharedKeyNetworkId, wifiNetwork);
            }
        }

        return indexed;
    }

    private static string? FindWifiNetworkName(NetworkInfo? network, Dictionary<string, List<WifiNetworkInfo>> servingWifiNetworks) =>
        network is not null && servingWifiNetworks.TryGetValue(network.Id, out var serving) && serving.Count == 1 ? serving[0].Ssid : null;
}
