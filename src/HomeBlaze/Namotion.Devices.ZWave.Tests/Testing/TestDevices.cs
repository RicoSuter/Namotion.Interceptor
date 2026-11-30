using Microsoft.Extensions.Logging.Abstractions;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Creates hubs and devices that are not connected, for the tests of components and devices.</summary>
internal static class TestDevices
{
    public static ZWaveHub CreateHub(TimeProvider? timeProvider = null) =>
        new(NullLogger<ZWaveHub>.Instance, NullLoggerFactory.Instance) { TimeProvider = timeProvider ?? TimeProvider.System };

    /// <summary>Creates a device and its hub, which has the device.</summary>
    public static ZWaveDevice CreateDevice(byte nodeId = 20, TimeProvider? timeProvider = null)
    {
        var hub = CreateHub(timeProvider);
        var device = new ZWaveDevice(hub, nodeId);
        hub.Devices = new() { [nodeId] = device };
        return device;
    }
}
