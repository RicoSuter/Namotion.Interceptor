using System.Net;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions.Discovery;

namespace Namotion.Devices.UniFi.Discovery;

/// <summary>
/// Finds UniFi consoles with the discovery request of UniFi devices, sent to UDP port 10001 of the local network.
/// </summary>
public sealed class UniFiConsoleDiscovery(IUdpDiscovery udpDiscovery) : SubjectDiscovery<UniFiConsole, UniFiDiscoveredConsole>
{
    private static readonly byte[] DiscoveryRequest = [0x01, 0x00, 0x00, 0x00];

    private const int DiscoveryPort = 10001;
    private static readonly TimeSpan ListeningWindow = TimeSpan.FromSeconds(3);

    /// <inheritdoc />
    protected override async IAsyncEnumerable<UniFiDiscoveredConsole> DiscoverAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var datagram in udpDiscovery.BroadcastAsync(DiscoveryPort, DiscoveryRequest, ListeningWindow, cancellationToken))
        {
            var reply = UniFiDiscoveryReply.TryParse(datagram.Payload.Span);
            if (reply is not null && ToResult(reply, datagram.SenderAddress) is { } result)
            {
                yield return result;
            }
        }
    }

    /// <returns>The console, or null when the reply is of another UniFi device, which has no Network version.</returns>
    internal static UniFiDiscoveredConsole? ToResult(UniFiDiscoveryReply reply, IPAddress senderAddress) =>
        reply.NetworkVersion is null
            ? null
            : new UniFiDiscoveredConsole(reply.MacAddress, senderAddress.ToString(), reply.Name, reply.Model, reply.NetworkVersion);
}
