using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Devices.Item;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Devices.Item.Statistics.Latest;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Networks.Item;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Reads the detail endpoints of one item of a site.
/// </summary>
/// <remarks>The site URL is the <see cref="UniFiConnection.ApiUrl"/> followed by <c>/sites/{siteId}</c>.</remarks>
internal static class UniFiSiteDetails
{
    internal static Task<AdoptedDeviceDetails?> ReadDeviceAsync(UniFiConnection connection, string siteUrl, Guid deviceId, CancellationToken cancellationToken) =>
        new WithDeviceItemRequestBuilder($"{siteUrl}/devices/{deviceId}", connection.Adapter).GetAsync(cancellationToken: cancellationToken);

    internal static Task<LatestStatisticsForADevice?> ReadDeviceStatisticsAsync(UniFiConnection connection, string siteUrl, Guid deviceId, CancellationToken cancellationToken) =>
        new LatestRequestBuilder($"{siteUrl}/devices/{deviceId}/statistics/latest", connection.Adapter).GetAsync(cancellationToken: cancellationToken);

    internal static Task<NetworkDetails?> ReadNetworkAsync(UniFiConnection connection, string siteUrl, Guid networkId, CancellationToken cancellationToken) =>
        new WithNetworkItemRequestBuilder($"{siteUrl}/networks/{networkId}", connection.Adapter).GetAsync(cancellationToken: cancellationToken);
}
