using HomeBlaze.Abstractions.Discovery;
using Namotion.Devices.Shelly.Bluetooth;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Devices.Shelly.Discovery;

/// <summary>
/// Finds the Shelly BLU devices with a button, and the encrypted ones, that the Shelly devices in the registry heard in
/// the last 10 minutes through their Bluetooth relay, and completes at once. Without a registry it finds nothing.
/// </summary>
public sealed class ShellyBluButtonDiscovery(IInterceptorSubjectContext context)
    : SubjectDiscovery<ShellyBluButton, ShellyDiscoveredBluDevice>
{
    /// <inheritdoc />
    protected override IAsyncEnumerable<ShellyDiscoveredBluDevice> DiscoverAsync(CancellationToken cancellationToken)
    {
        var registry = context.TryGetService<ISubjectRegistry>();
        if (registry is null)
            return AsyncEnumerable.Empty<ShellyDiscoveredBluDevice>();

        var gateways = registry.KnownSubjects.Keys.OfType<ShellyDevice>().ToArray();
        return GetDevices(gateways).ToAsyncEnumerable();
    }

    /// <summary>
    /// Merges the recent Bluetooth devices of the gateways by MAC address, keeping the strongest signal and its gateway
    /// and the latest time heard, and returns those with a button or encryption, ordered by MAC address.
    /// </summary>
    internal static IReadOnlyList<ShellyDiscoveredBluDevice> GetDevices(IReadOnlyList<ShellyDevice> gateways)
    {
        var heard = new List<(ShellyRecentBluetoothDevice Device, string? GatewayTitle)>();
        foreach (var gateway in gateways)
        {
            foreach (var device in gateway.BluetoothRelay.GetRecentDevices())
                heard.Add((device, gateway.Title));
        }

        var devices = new List<ShellyDiscoveredBluDevice>();
        foreach (var group in heard.GroupBy(entry => entry.Device.MacAddress, StringComparer.Ordinal))
        {
            if (!group.Any(entry => entry.Device.HasButton || entry.Device.IsEncrypted))
                continue;

            var strongest = group.MaxBy(entry => entry.Device.SignalStrength);
            devices.Add(new ShellyDiscoveredBluDevice(
                group.Key,
                group.Select(entry => entry.Device.Name).FirstOrDefault(name => name is not null),
                strongest.Device.SignalStrength,
                strongest.GatewayTitle,
                group.Any(entry => entry.Device.IsEncrypted),
                group.Max(entry => entry.Device.LastHeard)));
        }

        devices.Sort(static (left, right) => string.CompareOrdinal(left.MacAddress, right.MacAddress));
        return devices;
    }
}
