namespace Namotion.Devices.UniFi.KnownClients;

/// <summary>
/// A client the console listed once. Only what is needed to show it again after a restart is kept.
/// </summary>
internal sealed record KnownClient(string MacAddress, string? Name, DateTimeOffset LastSeen);
