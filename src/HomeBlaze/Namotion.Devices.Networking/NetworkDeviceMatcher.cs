using System.Net.NetworkInformation;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Devices.Networking;

/// <summary>
/// Finds the subject of the device behind each client a router lists. Stateless and thread-safe, so one instance
/// can serve every router of an integration.
/// </summary>
/// <typeparam name="TClient">The client entry type of the router integration.</typeparam>
/// <param name="getHostName">Gets the host name of a client, or null when it has none.</param>
/// <param name="isRouterSubject">
/// Whether a subject belongs to the router integration itself, such as the router and its access points, and is never
/// matched.
/// </param>
/// <param name="setDevicePath">Sets the device path of a client, or clears it with null.</param>
public sealed class NetworkDeviceMatcher<TClient>(
    Func<TClient, string?> getHostName,
    Func<IInterceptorSubject, bool> isRouterSubject,
    Action<TClient, string?> setDevicePath)
    where TClient : class, INetworkClient, IPresenceSensor
{
    /// <summary>
    /// Matches subjects to clients. A subject that reports the MAC address of a client (<see cref="INetworkAdapter"/>)
    /// matches that client. Any other subject matches by its IP address or its <see cref="INetworkHost.HostAddress"/>,
    /// as an IP address or as a host name, but only while it is connected (<see cref="IConnectionState"/>), as the
    /// router keeps the last address of an absent device, and only when a single client has it, a present one before
    /// absent ones. A host name matches the first label of a client's host name. A client that several subjects match
    /// gets none, so the result does not depend on the order of <paramref name="subjects"/>, and a match by MAC address
    /// wins over one by host. Router subjects and router client entries (<see cref="INetworkClient"/>), also those of
    /// another router integration, are never matched.
    /// </summary>
    /// <returns>The subject of each matched client.</returns>
    public IReadOnlyDictionary<TClient, IInterceptorSubject> Match(
        IEnumerable<IInterceptorSubject> subjects, IReadOnlyCollection<TClient> clients)
    {
        var clientIndex = new ClientIndex(clients, getHostName);
        var byMacAddress = new Dictionary<TClient, IInterceptorSubject?>();
        var byHost = new Dictionary<TClient, IInterceptorSubject?>();
        foreach (var subject in subjects)
        {
            if (subject is not INetworkClient &&
                subject is INetworkAdapter or INetworkHost &&
                !isRouterSubject(subject))
            {
                ClaimClient(clientIndex, subject, byMacAddress, byHost);
            }
        }

        return Combine(byMacAddress, byHost);
    }

    /// <summary>
    /// Sets the device path of every client to the canonical path of the subject that <see cref="Match"/> finds for
    /// it among the subjects of the registry, or clears it. Does nothing when <paramref name="context"/> has no
    /// <see cref="ISubjectRegistry"/> or no <see cref="ISubjectPathResolver"/>.
    /// </summary>
    public void ApplyDevicePaths(IInterceptorSubjectContext context, IReadOnlyCollection<TClient> clients)
    {
        var registry = context.TryGetService<ISubjectRegistry>();
        var pathResolver = context.TryGetService<ISubjectPathResolver>();
        if (registry is null || pathResolver is null)
        {
            return;
        }

        var devices = Match(registry.KnownSubjects.Keys, clients);
        foreach (var client in clients)
        {
            setDevicePath(client, devices.TryGetValue(client, out var device)
                ? pathResolver.GetPath(device, PathStyle.Canonical)
                : null);
        }
    }

    private static void ClaimClient(
        ClientIndex clientIndex,
        IInterceptorSubject subject,
        Dictionary<TClient, IInterceptorSubject?> byMacAddress,
        Dictionary<TClient, IInterceptorSubject?> byHost)
    {
        var adapter = subject as INetworkAdapter;
        if (MacAddresses.TryParse(adapter?.MacAddress, out var macAddress) &&
            clientIndex.FindByMacAddress(macAddress) is { } client)
        {
            Claim(byMacAddress, client, subject);
        }
        else if (subject is IConnectionState { IsConnected: true } &&
            clientIndex.FindByHost(adapter?.IpAddress, (subject as INetworkHost)?.HostAddress) is { } hostClient)
        {
            Claim(byHost, hostClient, subject);
        }
    }

    private static Dictionary<TClient, IInterceptorSubject> Combine(
        Dictionary<TClient, IInterceptorSubject?> byMacAddress, Dictionary<TClient, IInterceptorSubject?> byHost)
    {
        var matches = new Dictionary<TClient, IInterceptorSubject>(byMacAddress.Count + byHost.Count);
        foreach (var (client, subject) in byMacAddress)
        {
            if (subject is not null)
            {
                matches[client] = subject;
            }
        }

        foreach (var (client, subject) in byHost)
        {
            // A match by MAC address wins over one by host, also when the MAC address match is ambiguous.
            if (subject is not null && !byMacAddress.ContainsKey(client))
            {
                matches[client] = subject;
            }
        }

        return matches;
    }

    private static void Claim(Dictionary<TClient, IInterceptorSubject?> claims, TClient client, IInterceptorSubject subject)
    {
        // A second subject makes the client ambiguous: null keeps it claimed, so that a third cannot take it.
        claims[client] = claims.TryGetValue(client, out var claimed) && !ReferenceEquals(claimed, subject) ? null : subject;
    }

    private sealed class ClientIndex
    {
        private readonly Dictionary<PhysicalAddress, TClient> _byMacAddress = new();
        private readonly Dictionary<string, List<TClient>> _byIpAddress = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<TClient>> _byHostName = new(StringComparer.Ordinal);

        // Reused by every lookup of one match, which runs on one thread.
        private readonly List<TClient> _candidates = [];

        public ClientIndex(IReadOnlyCollection<TClient> clients, Func<TClient, string?> getHostName)
        {
            foreach (var client in clients)
            {
                if (MacAddresses.TryParse(client.MacAddress, out var macAddress))
                {
                    _byMacAddress[macAddress] = client;
                }

                Add(_byIpAddress, HostAddresses.NormalizeIpAddress(client.IpAddress), client);
                Add(_byHostName, HostAddresses.GetHostLabel(getHostName(client)), client);
            }
        }

        public TClient? FindByMacAddress(PhysicalAddress macAddress) => _byMacAddress.GetValueOrDefault(macAddress);

        /// <returns>The single client that the IP address or the host address leads to, a present one first.</returns>
        public TClient? FindByHost(string? ipAddress, string? hostAddress)
        {
            _candidates.Clear();
            AddCandidates(_byIpAddress, HostAddresses.NormalizeIpAddress(ipAddress));
            AddCandidates(_byIpAddress, HostAddresses.NormalizeIpAddress(hostAddress));
            AddCandidates(_byHostName, HostAddresses.GetHostLabel(hostAddress));

            TClient? present = null;
            var presentCount = 0;
            foreach (var candidate in _candidates)
            {
                if (candidate.IsPresent == true)
                {
                    present = candidate;
                    presentCount++;
                }
            }

            if (presentCount > 0)
            {
                return presentCount == 1 ? present : null;
            }

            return _candidates.Count == 1 ? _candidates[0] : null;
        }

        private static void Add(Dictionary<string, List<TClient>> index, string? key, TClient client)
        {
            if (key is null)
            {
                return;
            }

            if (!index.TryGetValue(key, out var clients))
            {
                clients = [];
                index[key] = clients;
            }

            clients.Add(client);
        }

        private void AddCandidates(Dictionary<string, List<TClient>> index, string? key)
        {
            if (key is null || !index.TryGetValue(key, out var clients))
            {
                return;
            }

            foreach (var client in clients)
            {
                if (!_candidates.Contains(client))
                {
                    _candidates.Add(client);
                }
            }
        }
    }
}
