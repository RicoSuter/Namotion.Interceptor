using Microsoft.Extensions.Logging.Abstractions;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Creates hubs and devices that are not connected, for the tests of components and devices.</summary>
internal static class TestDevices
{
    public static ZWaveHub CreateHub(TimeProvider? timeProvider = null) =>
        new(NullLogger<ZWaveHub>.Instance, NullLoggerFactory.Instance) { TimeProvider = timeProvider ?? TimeProvider.System };

    public static ZWaveDevice CreateDevice(byte nodeId = 20, TimeProvider? timeProvider = null) =>
        new(CreateHub(timeProvider), nodeId);
}
