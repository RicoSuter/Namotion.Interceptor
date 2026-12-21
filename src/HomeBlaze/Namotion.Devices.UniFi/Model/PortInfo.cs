namespace Namotion.Devices.UniFi.Model;

// PoEPower: from the internal API, null when its request failed in this poll.
internal sealed record PortInfo(
    int Index,
    UniFiPortState? State,
    UniFiPortConnector? Connector,
    int? Speed,
    int? MaximumSpeed,
    string? PoEStandard,
    UniFiPoEState? PoEState,
    decimal? PoEPower);
