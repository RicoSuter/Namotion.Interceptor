using Namotion.Interceptor.Testing;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Waits for the devices of a running hub.</summary>
internal static class ZWaveHubWaits
{
    /// <summary>
    /// Waits until the node's device has what <paramref name="find"/> looks for and the hub is connected, and returns it.
    /// The interview starts before the hub is connected, so a device can be complete before its operations work.
    /// </summary>
    public static async Task<T> WaitForAsync<T>(ZWaveHub hub, int nodeId, Func<ZWaveDevice, T?> find)
        where T : class
    {
        T? found = null;
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            // The connection last: a device of a new connection is found only once the hub is no longer connected to the old one.
            found = hub.Devices.TryGetValue(nodeId, out var device) ? find(device) : null;
            return found is not null && hub.IsConnected;
        });
        return found!;
    }

    /// <summary>
    /// Waits until a device can be added or removed. The connection first: the reason is derived from several properties,
    /// and the one of a reconnect is written before the connection ends.
    /// </summary>
    public static Task WaitForReadyAsync(ZWaveHub hub) =>
        AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.OperationBlockedReason is null, () => hub.OperationBlockedReason);

    /// <summary>Waits until the hub is connected and the switch of the node's endpoint has a value, and returns the switch.</summary>
    public static Task<ZWaveSwitch> WaitForSwitchAsync(ZWaveHub hub, int nodeId, int endpoint) =>
        WaitForAsync(hub, nodeId, device => device.Switches.GetValueOrDefault(endpoint) is { IsOn: not null } component ? component : null);
}
