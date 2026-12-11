namespace Namotion.Devices.UniFi.KnownClients;

/// <summary>
/// The content of the known client file: the site the clients were seen on and the clients.
/// </summary>
internal sealed record KnownClientFile(string? SiteId, IReadOnlyList<KnownClient> Clients);
