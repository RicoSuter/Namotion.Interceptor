using System.Net;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions.Discovery;
using Namotion.Devices.RtspCameras.Onvif;

namespace Namotion.Devices.RtspCameras.Discovery;

/// <summary>
/// Finds cameras with the discovery query of ONVIF, sent to the multicast group 239.255.255.250 and port 3702 of the local
/// network. A camera without ONVIF, or with ONVIF turned off, does not answer.
/// </summary>
public sealed class RtspCameraDiscovery(IUdpDiscovery udpDiscovery) : SubjectDiscovery<RtspCamera, RtspCameraDiscoveryResult>
{
    private const int DiscoveryPort = 3702;
    private static readonly IPAddress DiscoveryGroup = new([239, 255, 255, 250]);
    private static readonly TimeSpan ListeningWindow = TimeSpan.FromSeconds(3);

    /// <inheritdoc />
    protected override async IAsyncEnumerable<RtspCameraDiscoveryResult> DiscoverAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var foundHostAddresses = new HashSet<string>();
        await foreach (var datagram in udpDiscovery.MulticastAsync(
            DiscoveryGroup, DiscoveryPort, OnvifDiscoveryMessage.CreateProbe(), ListeningWindow, cancellationToken))
        {
            var hostAddress = datagram.SenderAddress.ToString();
            if (OnvifDiscoveryMessage.TryParse(datagram.Payload.ToArray(), hostAddress) is { } message && foundHostAddresses.Add(hostAddress))
            {
                yield return new RtspCameraDiscoveryResult(hostAddress, message.Port, message.Name, message.Model);
            }
        }
    }
}
