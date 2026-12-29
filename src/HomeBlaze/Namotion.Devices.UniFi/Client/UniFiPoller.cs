using Microsoft.Extensions.Logging;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Client.Internal;
using Namotion.Devices.UniFi.Client.Mapping;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Reads one site through the official Network API, and a few values through the internal API, and maps the responses
/// into a <see cref="UniFiSnapshot"/>.
/// </summary>
internal static class UniFiPoller
{
    private const int MaxDetailConcurrency = 4;

    /// <summary>
    /// A failing list fails the poll. A failing detail or statistics request of one item leaves that item's detail values null.
    /// A failing internal API request leaves the values it provides null; it never fails the poll, only canceling the poll does.
    /// </summary>
    internal static async Task<UniFiSnapshot> PollAsync(UniFiConnection connection, UniFiSite site, CancellationToken cancellationToken)
    {
        var siteUrl = UniFiSiteLists.GetSiteUrl(connection, site.Id);

        var versionTask = connection.GetApplicationVersionAsync(cancellationToken);
        var clientsTask = UniFiSiteLists.ReadClientsAsync(connection, siteUrl, cancellationToken);
        var devicesTask = UniFiSiteLists.ReadDevicesAsync(connection, siteUrl, cancellationToken);
        var networksTask = UniFiSiteLists.ReadNetworksAsync(connection, siteUrl, cancellationToken);
        var wifiTask = UniFiSiteLists.ReadWifiBroadcastsAsync(connection, siteUrl, cancellationToken);
        var zonesTask = UniFiSiteLists.ReadFirewallZonesAsync(connection, siteUrl, cancellationToken);
        await Task.WhenAll(versionTask, clientsTask, devicesTask, networksTask, wifiTask, zonesTask);

        var deviceOverviews = devicesTask.Result.Where(device => device.Id is not null).ToArray();
        var networkOverviews = networksTask.Result.Where(network => network.Id is not null).ToArray();
        var deviceDetails = new AdoptedDeviceDetails?[deviceOverviews.Length];
        var deviceStatistics = new LatestStatisticsForADevice?[deviceOverviews.Length];
        var networkDetails = new NetworkDetails?[networkOverviews.Length];

        UniFiInternalRead<UniFiInternalDevice> internalDevices = default;
        UniFiInternalRead<UniFiInternalClient> internalClients = default;
        var work = new List<Func<CancellationToken, ValueTask>>(deviceOverviews.Length * 2 + networkOverviews.Length + 2)
        {
            async token => internalDevices = await connection.Internal.ReadDevicesAsync(site.InternalReference, token),
            async token => internalClients = await connection.Internal.ReadClientsAsync(site.InternalReference, token)
        };
        AddDeviceWork(work, connection, siteUrl, deviceOverviews, deviceDetails, deviceStatistics);
        AddNetworkWork(work, connection, siteUrl, networkOverviews, networkDetails);
        await Parallel.ForEachAsync(work, new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxDetailConcurrency,
            CancellationToken = cancellationToken
        }, static async (action, token) => await action(token));

        var networks = UniFiNetworkMapper.MapNetworks(networkOverviews, networkDetails, UniFiNetworkMapper.GetZoneNames(zonesTask.Result));
        var (clients, remoteClientCount) = UniFiClientMapper.Map(clientsTask.Result, internalClients.Items);
        var snapshot = new UniFiSnapshot(
            versionTask.Result,
            UniFiDeviceMapper.Map(deviceOverviews, deviceDetails, deviceStatistics, internalDevices.Items),
            clients,
            remoteClientCount,
            networks,
            UniFiNetworkMapper.MapWifiNetworks(wifiTask.Result, networks));

        // Only once the poll succeeded, so that a poll that fails as a whole does not start or end a run of failures.
        connection.Internal.Report(internalDevices.Failure, internalClients.Failure);
        return snapshot;
    }

    private static void AddDeviceWork(
        List<Func<CancellationToken, ValueTask>> work,
        UniFiConnection connection,
        string siteUrl,
        AdoptedDeviceOverview[] overviews,
        AdoptedDeviceDetails?[] details,
        LatestStatisticsForADevice?[] statistics)
    {
        for (var index = 0; index < overviews.Length; index++)
        {
            var deviceId = overviews[index].Id!.Value;
            var slot = index;
            work.Add(async token => details[slot] = await ReadDetailAsync(connection, $"devices/{deviceId}",
                innerToken => UniFiSiteDetails.ReadDeviceAsync(connection, siteUrl, deviceId, innerToken), token));
            work.Add(async token => statistics[slot] = await ReadDetailAsync(connection, $"devices/{deviceId}/statistics/latest",
                innerToken => UniFiSiteDetails.ReadDeviceStatisticsAsync(connection, siteUrl, deviceId, innerToken), token));
        }
    }

    private static void AddNetworkWork(
        List<Func<CancellationToken, ValueTask>> work,
        UniFiConnection connection,
        string siteUrl,
        NetworkOverview[] overviews,
        NetworkDetails?[] details)
    {
        for (var index = 0; index < overviews.Length; index++)
        {
            var networkId = overviews[index].Id!.Value;
            var slot = index;
            work.Add(async token => details[slot] = await ReadDetailAsync(connection, $"networks/{networkId}",
                innerToken => UniFiSiteDetails.ReadNetworkAsync(connection, siteUrl, networkId, innerToken), token));
        }
    }

    /// <summary>
    /// Only a <see cref="UniFiException"/> (an error response) leaves the detail empty. A rejected API key or certificate,
    /// which concerns the whole connection, and a transport failure such as a timeout or a connection error propagate and
    /// fail the poll.
    /// </summary>
    private static async ValueTask<T?> ReadDetailAsync<T>(UniFiConnection connection, string endpoint, Func<CancellationToken, Task<T?>> request, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await connection.SendAsync(endpoint, request, cancellationToken);
        }
        catch (UniFiException exception) when (exception is not (UniFiAuthenticationException or UniFiCertificateException))
        {
            connection.Logger.LogDebug(exception, "The UniFi request for '{Endpoint}' failed, its values stay empty.", endpoint);
            return null;
        }
    }
}
