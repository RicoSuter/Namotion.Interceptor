using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Client.Generated.V1.Sites.Item;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Reads the list endpoints of one site completely, page by page.
/// </summary>
internal static class UniFiSiteLists
{
    internal static Task<IReadOnlyList<ClientOverview>> ReadClientsAsync(UniFiConnection connection, WithSiteItemRequestBuilder site, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<ClientOverview>("clients", async (offset, limit, token) =>
        {
            var page = await site.Clients.GetAsync(configuration =>
            {
                configuration.QueryParameters.Offset = offset;
                configuration.QueryParameters.Limit = limit;
            }, token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<AdoptedDeviceOverview>> ReadDevicesAsync(UniFiConnection connection, WithSiteItemRequestBuilder site, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<AdoptedDeviceOverview>("devices", async (offset, limit, token) =>
        {
            var page = await site.Devices.GetAsync(configuration =>
            {
                configuration.QueryParameters.Offset = offset;
                configuration.QueryParameters.Limit = limit;
            }, token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<NetworkOverview>> ReadNetworksAsync(UniFiConnection connection, WithSiteItemRequestBuilder site, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<NetworkOverview>("networks", async (offset, limit, token) =>
        {
            var page = await site.Networks.GetAsync(configuration =>
            {
                configuration.QueryParameters.Offset = offset;
                configuration.QueryParameters.Limit = limit;
            }, token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<WifiBroadcastOverview>> ReadWifiBroadcastsAsync(UniFiConnection connection, WithSiteItemRequestBuilder site, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<WifiBroadcastOverview>("wifi/broadcasts", async (offset, limit, token) =>
        {
            var page = await site.Wifi.Broadcasts.GetAsync(configuration =>
            {
                configuration.QueryParameters.Offset = offset;
                configuration.QueryParameters.Limit = limit;
            }, token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);

    internal static Task<IReadOnlyList<FirewallZone>> ReadFirewallZonesAsync(UniFiConnection connection, WithSiteItemRequestBuilder site, CancellationToken cancellationToken) =>
        connection.ReadAllPagesAsync<FirewallZone>("firewall/zones", async (offset, limit, token) =>
        {
            var page = await site.Firewall.Zones.GetAsync(configuration =>
            {
                configuration.QueryParameters.Offset = offset;
                configuration.QueryParameters.Limit = limit;
            }, token);
            return page is null ? null : (page.Data ?? [], page.Offset, page.TotalCount);
        }, cancellationToken);
}
