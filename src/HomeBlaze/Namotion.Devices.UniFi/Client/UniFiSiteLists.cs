using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Clients;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Devices;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Firewall.Zones;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Networks;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item.Wifi.Broadcasts;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Reads the list endpoints of one site completely, page by page.
/// </summary>
/// <remarks>The site URL comes from <see cref="GetSiteUrl"/>.</remarks>
internal static class UniFiSiteLists
{
    // The list and detail requests of a poll create their builders from a URL below it: a builder reached through
    // UniFiConnection.Api expands its URL template on every request, which allocates a string per character.
    /// <returns>The URL below which the official API endpoints of the site are, without a trailing slash.</returns>
    internal static string GetSiteUrl(UniFiConnection connection, Guid siteId) => $"{connection.ApiUrl}/sites/{siteId}";

    internal static Task<IReadOnlyList<ClientOverview>> ReadClientsAsync(UniFiConnection connection, string siteUrl, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<ClientOverview>("clients", async (offset, limit, token) =>
        {
            var page = await new ClientsRequestBuilder(GetPageUrl(siteUrl, "clients", offset, limit), connection.Adapter).GetAsync(cancellationToken: token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<AdoptedDeviceOverview>> ReadDevicesAsync(UniFiConnection connection, string siteUrl, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<AdoptedDeviceOverview>("devices", async (offset, limit, token) =>
        {
            var page = await new DevicesRequestBuilder(GetPageUrl(siteUrl, "devices", offset, limit), connection.Adapter).GetAsync(cancellationToken: token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<NetworkOverview>> ReadNetworksAsync(UniFiConnection connection, string siteUrl, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<NetworkOverview>("networks", async (offset, limit, token) =>
        {
            var page = await new NetworksRequestBuilder(GetPageUrl(siteUrl, "networks", offset, limit), connection.Adapter).GetAsync(cancellationToken: token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<WifiBroadcastOverview>> ReadWifiBroadcastsAsync(UniFiConnection connection, string siteUrl, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<WifiBroadcastOverview>("wifi/broadcasts", async (offset, limit, token) =>
        {
            var page = await new BroadcastsRequestBuilder(GetPageUrl(siteUrl, "wifi/broadcasts", offset, limit), connection.Adapter).GetAsync(cancellationToken: token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<FirewallZone>> ReadFirewallZonesAsync(UniFiConnection connection, string siteUrl, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<FirewallZone>("firewall/zones", async (offset, limit, token) =>
        {
            var page = await new ZonesRequestBuilder(GetPageUrl(siteUrl, "firewall/zones", offset, limit), connection.Adapter).GetAsync(cancellationToken: token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    private static string GetPageUrl(string siteUrl, string list, int offset, int limit) =>
        $"{siteUrl}/{list}?offset={offset}&limit={limit}";
}
