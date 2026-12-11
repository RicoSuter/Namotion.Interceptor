using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Networking;

/// <summary>
/// An entry a router or controller lists for a device it sees on the network, not the device itself. Device matchers,
/// which link router clients to the subjects of their devices through <see cref="INetworkAdapter"/> and
/// <see cref="INetworkHost"/>, never take a network client for a device. A type that implements both this and
/// <see cref="INetworkAdapter"/> is treated as a client and never matched as a device.
/// </summary>
[SubjectAbstraction]
[Description("Entry a router or controller lists for a device it sees on the network, with its IP and MAC address.")]
public interface INetworkClient
{
    /// <summary>
    /// The IP address of the client.
    /// </summary>
    [State(Position = 860)]
    [Category("Network")]
    string? IpAddress { get; }

    /// <summary>
    /// The MAC address of the client.
    /// </summary>
    [State(Position = 861)]
    [Category("Network")]
    string? MacAddress { get; }

    /// <summary>
    /// Whether the client is connected wirelessly.
    /// </summary>
    [State(Position = 864)]
    [Category("Network")]
    bool? IsWireless { get; }
}
