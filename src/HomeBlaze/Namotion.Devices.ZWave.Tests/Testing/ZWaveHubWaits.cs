using Namotion.Interceptor.Testing;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Waits for the devices of a running hub.</summary>
internal static class ZWaveHubWaits
{
    /// <summary>Waits until the node's device has the switch of the endpoint and the switch has a value, and returns the switch.</summary>
    public static async Task<ZWaveSwitch> WaitForSwitchAsync(ZWaveHub hub, int nodeId, int endpoint)
    {
        ZWaveSwitch? component = null;
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.Devices.TryGetValue(nodeId, out var device) &&
            device.Switches.TryGetValue(endpoint, out component) &&
            component.IsOn is not null);
        return component!;
    }
}
