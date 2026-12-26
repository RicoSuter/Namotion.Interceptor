using System.Collections.Frozen;
using System.Collections.Immutable;
using Namotion.ZWave;
using Namotion.ZWave.NodeCache;
using Namotion.ZWave.Transport;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The configuration a connection of a <see cref="ZWaveHub"/> depends on. Two snapshots are equal when a reconnect is not
/// needed: a changed name of a device does not count, a changed connection, SDK option, home ID or hidden device does.
/// </summary>
internal sealed record ZWaveHubSettings(
    string? PortName,
    string? Host,
    int Port,
    bool SetWakeUpDestination,
    bool ConfigureLifeline,
    bool ReadLinkDiagnostics,
    uint? HomeId,
    ImmutableArray<byte> HiddenNodeIds)
{
    private const int MaximumNodeId = 232;

    /// <summary>Takes a snapshot of the hub's configuration; the hidden node IDs are sorted.</summary>
    public static ZWaveHubSettings From(ZWaveHub hub) => new(
        Normalize(hub.PortName),
        Normalize(hub.Host),
        hub.Port,
        hub.SetWakeUpDestination,
        hub.ConfigureLifeline,
        hub.ReadLinkDiagnostics,
        hub.HomeId,
        [.. hub.DeviceConfigurations
            .Where(entry => entry.Value.IsHidden && entry.Key is >= 1 and <= MaximumNodeId)
            .Select(entry => (byte)entry.Key)
            .Order()]);

    /// <summary>Gets why no connection can be made with these settings, or null.</summary>
    public string? Error => (PortName, Host) switch
    {
        (null, null) => "Set a serial port, or the host and port of a network bridge.",
        (not null, not null) => "Set either a serial port or a host, not both.",
        (null, not null) when Port is < 1 or > 65535 => "Set a port from 1 to 65535 for the network bridge.",
        _ => null
    };

    /// <summary>Creates the transport: the serial port, or the network bridge.</summary>
    public IZWaveTransport CreateTransport() => PortName is not null ? new SerialTransport(PortName) : new TcpTransport(Host!, Port);

    /// <summary>
    /// Creates the SDK options. When the device configurations apply and devices are hidden, every node ID but the hidden
    /// ones is active, as the nodes are not known before the connect; otherwise every node is.
    /// </summary>
    public ZWaveControllerOptions CreateOptions(bool appliesConfigurations, IZWaveNodeCache? nodeCache, TimeProvider timeProvider) => new()
    {
        ActiveNodeIds = appliesConfigurations && !HiddenNodeIds.IsEmpty
            ? Enumerable.Range(1, MaximumNodeId).Select(nodeId => (byte)nodeId).Except(HiddenNodeIds).ToFrozenSet()
            : null,
        SetWakeUpDestination = SetWakeUpDestination,
        ConfigureLifeline = ConfigureLifeline,
        ReadLinkDiagnostics = ReadLinkDiagnostics,
        StopNetworkManagementOnConnect = true,
        NodeCache = nodeCache,
        TimeProvider = timeProvider
    };

    /// <inheritdoc />
    public bool Equals(ZWaveHubSettings? other) =>
        other is not null &&
        PortName == other.PortName &&
        Host == other.Host &&
        Port == other.Port &&
        SetWakeUpDestination == other.SetWakeUpDestination &&
        ConfigureLifeline == other.ConfigureLifeline &&
        ReadLinkDiagnostics == other.ReadLinkDiagnostics &&
        HomeId == other.HomeId &&
        HiddenNodeIds.SequenceEqual(other.HiddenNodeIds);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(PortName, Host, Port, SetWakeUpDestination, ConfigureLifeline, ReadLinkDiagnostics, HomeId, HiddenNodeIds.Length);

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
