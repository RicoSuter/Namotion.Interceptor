using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

/// <summary>A node of a Z-Wave network.</summary>
[InterceptorSubject]
public partial class ZWaveDevice
{
    private readonly ZWaveHub _hub;

    internal ZWaveDevice(ZWaveHub hub, byte nodeId)
    {
        _hub = hub;
        NodeId = nodeId;
    }

    /// <summary>Gets the node ID.</summary>
    [State(Position = 1)]
    public int NodeId { get; }

    internal ZWaveHub Hub => _hub;

    internal Task SendAsync(byte endpointIndex, Func<ZWaveEndpoint, CancellationToken, Task> send, Func<ZWaveEndpoint, CancellationToken, Task>? readBack, CancellationToken cancellationToken) =>
        throw new InvalidOperationException($"Node {NodeId} is not connected.");
}
