using HomeBlaze.Abstractions.Discovery;

namespace Namotion.Devices.RtspCameras.Discovery;

/// <summary>
/// A camera that answered the discovery query of ONVIF. Cameras are told apart by their address, so there is one per host.
/// </summary>
/// <param name="HostAddress">The IPv4 address the answer came from.</param>
/// <param name="OnvifPort">The port of ONVIF on that address.</param>
/// <param name="Name">The name the camera announces, or null.</param>
/// <param name="Model">The model the camera announces, or null.</param>
public sealed record RtspCameraDiscoveryResult(string HostAddress, int OnvifPort, string? Name, string? Model) : IDiscoveryResult<RtspCamera>
{
    /// <inheritdoc />
    public string Key => HostAddress;

    /// <inheritdoc />
    public string DisplayName => Name ?? "RTSP camera";

    /// <inheritdoc />
    public string? Detail => Model is null ? HostAddress : $"{Model}, {HostAddress}";

    /// <inheritdoc />
    public bool Matches(RtspCamera subject) =>
        StreamAddress.TryParse(subject.StreamUrl, out var url, out _) && url.Host == HostAddress;
}
