using HomeBlaze.Abstractions.Discovery;
using HomeBlaze.Abstractions.Networking;

namespace Namotion.Devices.UniFi.Discovery;

/// <summary>
/// A UniFi console that answered the discovery request sent to UDP port 10001.
/// </summary>
/// <param name="MacAddress">The MAC address of the console in upper case with colons.</param>
/// <param name="HostAddress">The IPv4 address to configure as <see cref="UniFiConsole.HostAddress"/>.</param>
/// <param name="Name">The host name the console announces, or null.</param>
/// <param name="Model">The short model, such as <c>UCGF</c>, or null.</param>
/// <param name="NetworkVersion">The version of the Network application.</param>
public sealed record UniFiDiscoveredConsole(string MacAddress, string HostAddress, string? Name, string? Model, string NetworkVersion) : IDiscoveryResult<UniFiConsole>
{
    /// <inheritdoc />
    public string Key => MacAddress;

    /// <inheritdoc />
    public string DisplayName => Name ?? "UniFi console";

    /// <inheritdoc />
    public string? Detail => Model is null
        ? $"Network {NetworkVersion}, {HostAddress}"
        : $"{Model}, Network {NetworkVersion}, {HostAddress}";

    /// <inheritdoc />
    public bool Matches(UniFiConsole subject) =>
        MacAddressComparison.AreEqual(subject.MacAddress, MacAddress) ||
        string.Equals(subject.HostAddress?.Trim(), HostAddress, StringComparison.OrdinalIgnoreCase);
}
