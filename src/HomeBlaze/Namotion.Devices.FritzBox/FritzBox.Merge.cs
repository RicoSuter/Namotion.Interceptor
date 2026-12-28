using HomeBlaze.Abstractions.Networking;
using Namotion.Devices.FritzBox.Model;
using Namotion.Devices.FritzBox.Parsing;

namespace Namotion.Devices.FritzBox;

public partial class FritzBox
{
    // Read and written by the polling loop only.
    private string? _stateSerialNumber;
    private IReadOnlyDictionary<string, string>? _filterProfiles;

    /// <summary>
    /// Writes one poll onto the subjects. Existing subjects are patched in place, and a collection is replaced only
    /// when its members change. Called by the polling loop only.
    /// </summary>
    /// <param name="snapshot">The values the poll read.</param>
    /// <param name="commandGeneration">
    /// <see cref="CommandGeneration"/> read before the poll started. A switch state or internet access read before a
    /// later command is stale and not written.
    /// </param>
    internal void ApplySnapshot(FritzBoxSnapshot snapshot, long commandGeneration)
    {
        if (snapshot.Router.SerialNumber is { } serialNumber)
        {
            if (_stateSerialNumber is not null && _stateSerialNumber != serialNumber)
            {
                ClearRouterState();
            }

            _stateSerialNumber = serialNumber;
        }

        ApplyRouter(snapshot);

        var hosts = IndexHosts(snapshot.Hosts);

        // The owning collection first: a new client gets its parent edge from it before an access point shares it.
        // A poll that could not read the profiles keeps the last names, so a transient fault does not clear them.
        _filterProfiles = snapshot.FilterProfiles ?? _filterProfiles;
        ApplyClients(SelectClientHosts(hosts, snapshot.Mesh), snapshot.Mesh, _filterProfiles, commandGeneration);
        ApplyAccessPoints(snapshot.Mesh, hosts);
        ApplyWlans(snapshot.Wlans, commandGeneration);
    }

    private void ClearRouterState()
    {
        _stateSerialNumber = null;
        _filterProfiles = null;
        Clients = new Dictionary<string, FritzBoxClient>(StringComparer.Ordinal);
        AccessPoints = new Dictionary<string, FritzBoxAccessPoint>(StringComparer.Ordinal);
        Wlans = new Dictionary<string, FritzBoxWlan>(StringComparer.Ordinal);
        Model = null;
        SerialNumber = null;
        HardwareRevision = null;
        SoftwareVersion = null;
        AvailableSoftwareUpdate = null;
        Uptime = null;
        IsInternetConnected = null;
        ExternalIpAddress = null;
        ExternalIpv6Address = null;
        InternetConnectionUptime = null;
        MaximumUploadRate = null;
        MaximumDownloadRate = null;
        UploadRate = null;
        DownloadRate = null;
        PresentedPublicKeyPin = null;
        PresentedCertificateFingerprint = null;
        LastUpdated = null;
    }

    private void ApplyRouter(FritzBoxSnapshot snapshot)
    {
        ApplyRouterInfo(snapshot.Router);
        AvailableSoftwareUpdate = snapshot.AvailableSoftwareUpdate;
        ApplyInternet(snapshot.Internet);
        UploadRate = snapshot.Traffic?.UploadRate;
        DownloadRate = snapshot.Traffic?.DownloadRate;
        MaximumUploadRate = snapshot.Traffic?.MaximumUploadRate;
        MaximumDownloadRate = snapshot.Traffic?.MaximumDownloadRate;
    }

    private void ApplyRouterInfo(RouterInfo router)
    {
        Model = router.Model;
        SerialNumber = router.SerialNumber;
        HardwareRevision = router.HardwareRevision;
        SoftwareVersion = router.SoftwareVersion;
        Uptime = router.Uptime;
    }

    private void ApplyInternet(InternetInfo? internet)
    {
        IsInternetConnected = internet?.IsConnected;
        ExternalIpAddress = internet?.ExternalIpAddress;
        ExternalIpv6Address = internet?.ExternalIpv6Address;
        InternetConnectionUptime = internet?.Uptime;
    }

    /// <returns>The hosts by normalized MAC address, without entries without an address; the last of repeated
    /// addresses wins.</returns>
    private static Dictionary<string, HostEntry> IndexHosts(IReadOnlyList<HostEntry> hosts)
    {
        var indexed = new Dictionary<string, HostEntry>(hosts.Count, StringComparer.Ordinal);
        foreach (var host in hosts)
        {
            if (MacAddresses.Normalize(host.MacAddress) is { } macAddress)
            {
                indexed[macAddress] = host;
            }
        }

        return indexed;
    }

    /// <returns>The hosts that are clients: every host but the addresses of mesh nodes.</returns>
    private static Dictionary<string, HostEntry> SelectClientHosts(Dictionary<string, HostEntry> hosts, MeshTopology? mesh)
    {
        if (mesh is null)
        {
            return hosts;
        }

        var selected = new Dictionary<string, HostEntry>(hosts.Count, StringComparer.Ordinal);
        foreach (var (macAddress, host) in hosts)
        {
            if (!mesh.MeshMacAddresses.Contains(macAddress))
            {
                selected[macAddress] = host;
            }
        }

        return selected;
    }

    /// <summary>
    /// Applies the hosts to the clients. A client whose host is no longer listed stays for one more poll as absent and
    /// is removed on the next, so that its final absence is recorded: history resolves the path of a change only after
    /// the change is written, and skips a subject that is detached by then.
    /// </summary>
    private void ApplyClients(
        Dictionary<string, HostEntry> hosts, MeshTopology? mesh, IReadOnlyDictionary<string, string>? filterProfiles, long commandGeneration)
    {
        var current = Clients;
        var isChanged = HasClientKeyChange(current, hosts);
        var next = isChanged ? new Dictionary<string, FritzBoxClient>(hosts.Count, StringComparer.Ordinal) : current;
        foreach (var (macAddress, host) in hosts)
        {
            var isNew = !current.TryGetValue(macAddress, out var client);
            client ??= new FritzBoxClient(this, macAddress);

            ClientPosition? position = null;
            if (host.IsActive)
            {
                mesh?.ClientPositions.TryGetValue(macAddress, out position);
            }

            client.Update(host, position, filterProfiles);
            ApplyInternetAccess(client, host, isNew, commandGeneration);
            if (isChanged)
            {
                next[macAddress] = client;
            }
        }

        foreach (var (macAddress, client) in current)
        {
            // A client that departed in the previous poll is left out of next and so removed.
            if (hosts.ContainsKey(macAddress) || client.IsDeparted)
            {
                continue;
            }

            client.Depart();
            if (isChanged)
            {
                next[macAddress] = client;
            }
        }

        if (isChanged)
        {
            Clients = next;
        }
    }

    private void ApplyInternetAccess(FritzBoxClient client, HostEntry host, bool isNew, long commandGeneration)
    {
        // Same discipline as ApplySwitchState: a block or allow command completing during the poll is not overwritten.
        lock (_commandStateLock)
        {
            if (isNew || commandGeneration == CommandGeneration)
            {
                client.UpdateInternetAccess(host);
            }
        }
    }

    private void ApplyAccessPoints(MeshTopology? mesh, Dictionary<string, HostEntry> hosts)
    {
        var infos = new Dictionary<string, AccessPointInfo>(StringComparer.Ordinal);
        foreach (var info in mesh?.AccessPoints ?? [])
        {
            infos[info.MacAddress] = info;
        }

        var current = AccessPoints;
        var isChanged = !HasSameKeys(current, infos);
        var next = isChanged ? new Dictionary<string, FritzBoxAccessPoint>(infos.Count, StringComparer.Ordinal) : current;
        foreach (var (macAddress, info) in infos)
        {
            if (!current.TryGetValue(macAddress, out var accessPoint))
            {
                accessPoint = new FritzBoxAccessPoint(macAddress);
            }

            accessPoint.Update(info, FindIpAddress(info, hosts));
            ApplyAccessPointClients(accessPoint);
            if (isChanged)
            {
                next[macAddress] = accessPoint;
            }
        }

        if (isChanged)
        {
            AccessPoints = next;
        }
    }

    private void ApplyAccessPointClients(FritzBoxAccessPoint accessPoint)
    {
        if (HasSameClients(accessPoint))
        {
            return;
        }

        var next = new Dictionary<string, FritzBoxClient>(StringComparer.Ordinal);
        foreach (var client in Clients.Values)
        {
            if (client.AccessPointMacAddress == accessPoint.MacAddress)
            {
                next[client.MacAddress] = client;
            }
        }

        accessPoint.Clients = next;
    }

    /// <returns>Whether the access point already holds exactly the clients positioned at it.</returns>
    private bool HasSameClients(FritzBoxAccessPoint accessPoint)
    {
        var current = accessPoint.Clients;
        var count = 0;
        foreach (var client in Clients.Values)
        {
            if (client.AccessPointMacAddress != accessPoint.MacAddress)
            {
                continue;
            }

            if (!current.TryGetValue(client.MacAddress, out var existing) || !ReferenceEquals(existing, client))
            {
                return false;
            }

            count++;
        }

        return count == current.Count;
    }

    private void ApplyWlans(IReadOnlyList<WlanInfo> wlans, long commandGeneration)
    {
        var infos = new Dictionary<string, WlanInfo>(StringComparer.Ordinal);
        foreach (var wlan in wlans)
        {
            infos[wlan.Role] = wlan;
        }

        var current = Wlans;
        var isChanged = !HasSameKeys(current, infos);
        var next = isChanged ? new Dictionary<string, FritzBoxWlan>(infos.Count, StringComparer.Ordinal) : current;

        foreach (var (role, info) in infos)
        {
            var isNew = !current.TryGetValue(role, out var wlan);
            wlan ??= role == FritzBoxWlanRoles.Guest
                ? new FritzBoxGuestWlan(this, info.ServiceType)
                : new FritzBoxWlan(role, info.ServiceType);
            wlan.Update(info);
            ApplySwitchState(wlan, info.IsEnabled, isNew, commandGeneration);
            if (isChanged)
            {
                next[role] = wlan;
            }
        }

        if (isChanged)
        {
            Wlans = next;
        }
    }

    private void ApplySwitchState(FritzBoxWlan wlan, bool? isEnabled, bool isNew, long commandGeneration)
    {
        // A command raises the generation under this lock, so it cannot complete between the check and the write
        // and have its new switch state overwritten by this older poll.
        lock (_commandStateLock)
        {
            if (isNew || commandGeneration == CommandGeneration)
            {
                wlan.IsOn = isEnabled;
            }
        }
    }

    /// <returns>The IP address the host list reports for any address of the access point, its device address
    /// first.</returns>
    private static string? FindIpAddress(AccessPointInfo info, Dictionary<string, HostEntry> hosts)
    {
        if (GetIpAddress(info.MacAddress, hosts) is { } ipAddress)
        {
            return ipAddress;
        }

        foreach (var macAddress in info.MacAddresses)
        {
            if (GetIpAddress(macAddress, hosts) is { } interfaceIpAddress)
            {
                return interfaceIpAddress;
            }
        }

        return null;
    }

    private static string? GetIpAddress(string macAddress, Dictionary<string, HostEntry> hosts) =>
        hosts.TryGetValue(macAddress, out var host) ? StringValues.NullIfBlank(host.IpAddress) : null;

    /// <returns>Whether applying <paramref name="hosts"/> adds a client or removes one that departed in the previous
    /// poll; a client that departs now is kept and so changes nothing.</returns>
    private static bool HasClientKeyChange(Dictionary<string, FritzBoxClient> current, Dictionary<string, HostEntry> hosts)
    {
        foreach (var macAddress in hosts.Keys)
        {
            if (!current.ContainsKey(macAddress))
            {
                return true;
            }
        }

        foreach (var (macAddress, client) in current)
        {
            if (client.IsDeparted && !hosts.ContainsKey(macAddress))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasSameKeys<TCurrent, TNext>(Dictionary<string, TCurrent> current, Dictionary<string, TNext> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        foreach (var key in next.Keys)
        {
            if (!current.ContainsKey(key))
            {
                return false;
            }
        }

        return true;
    }
}
