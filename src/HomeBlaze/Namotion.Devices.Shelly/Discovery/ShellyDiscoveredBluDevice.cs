using HomeBlaze.Abstractions.Discovery;

namespace Namotion.Devices.Shelly.Discovery;

/// <summary>
/// A Shelly BLU device with a button, or an encrypted one, that a Shelly device with the Bluetooth relay heard recently.
/// </summary>
/// <param name="MacAddress">The MAC address in upper case with colons.</param>
/// <param name="ModelName">The local name it broadcasts, such as <c>SBBT-002C</c>, or null when no gateway received one.</param>
/// <param name="SignalStrength">The strongest signal strength among the Shelly devices that heard it, in dBm.</param>
/// <param name="GatewayTitle">The title of the Shelly device that heard it with that signal strength, or null while that device has no name, device information or host address.</param>
/// <param name="IsEncrypted">Whether it broadcasts encrypted, so the button needs its encryption key.</param>
/// <param name="LastHeard">The latest time any of the Shelly devices heard it.</param>
public sealed record ShellyDiscoveredBluDevice(string MacAddress, string? ModelName, int SignalStrength, string? GatewayTitle, bool IsEncrypted, DateTimeOffset LastHeard)
    : IDiscoveryResult<ShellyBluButton>
{
    /// <inheritdoc />
    public string Key => MacAddress;

    /// <inheritdoc />
    public string DisplayName => ModelName is null ? MacAddress : $"{ModelName} {MacAddress}";

    /// <inheritdoc />
    public string? Detail => $"{SignalStrength} dBm at {GatewayTitle ?? "a Shelly device"}{(IsEncrypted ? ", encrypted" : string.Empty)}";

    /// <inheritdoc />
    public bool Matches(ShellyBluButton subject) => subject.NormalizedMacAddress == MacAddress;
}
