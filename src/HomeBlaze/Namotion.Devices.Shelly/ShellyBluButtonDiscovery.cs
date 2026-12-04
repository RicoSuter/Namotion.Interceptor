using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions.Discovery;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Devices.Shelly;

/// <summary>
/// Finds the Shelly BLU devices with a button, and the encrypted ones, that the Shelly devices in the registry heard in
/// the last 10 minutes through their Bluetooth relay. A scan reads the lists again every second until it is canceled,
/// so a button pressed during the scan is found. Without a registry it finds nothing.
/// </summary>
public sealed class ShellyBluButtonDiscovery(IInterceptorSubjectContext context, TimeProvider timeProvider)
    : SubjectDiscovery<ShellyBluButton, ShellyDiscoveredBluDevice>
{
    internal static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(1);

    /// <inheritdoc />
    protected override async IAsyncEnumerable<ShellyDiscoveredBluDevice> DiscoverAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var registry = context.TryGetService<ISubjectRegistry>();
        if (registry is null)
            yield break;

        var gateways = registry.KnownSubjects.Keys.OfType<ShellyDevice>().ToArray();
        var yieldedMacAddresses = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            foreach (var device in GetDevices(gateways))
            {
                if (yieldedMacAddresses.Add(device.MacAddress))
                    yield return device;
            }

            try
            {
                await Task.Delay(ReadInterval, timeProvider, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// Merges the recent Bluetooth devices of the gateways by MAC address, keeping the strongest signal and its gateway,
    /// and returns those with a button or encryption, ordered by MAC address.
    /// </summary>
    internal static IReadOnlyList<ShellyDiscoveredBluDevice> GetDevices(IReadOnlyList<ShellyDevice> gateways)
    {
        var heard = new List<(ShellyRecentBluetoothDevice Device, string? GatewayTitle)>();
        foreach (var gateway in gateways)
        {
            foreach (var device in gateway.GetRecentBluetoothDevices())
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
                group.Any(entry => entry.Device.IsEncrypted)));
        }

        devices.Sort(static (left, right) => string.CompareOrdinal(left.MacAddress, right.MacAddress));
        return devices;
    }
}
