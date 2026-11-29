using Microsoft.Extensions.Logging;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

public partial class ZWaveDevice
{
    /// <summary>
    /// Sends a request to an endpoint and reads the value back unless the node reports through its lifeline. A request to a
    /// node that can sleep waits at most <see cref="WakeUpTimeout"/> for its wake-up.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stick is not connected, the node or endpoint is not in the network, or the node is presumed dead.</exception>
    /// <exception cref="TimeoutException">A sleeping node did not wake up in time.</exception>
    internal async Task SendAsync(byte endpointIndex, Func<ZWaveEndpoint, CancellationToken, Task> send, Func<ZWaveEndpoint, CancellationToken, Task>? readBack, CancellationToken cancellationToken)
    {
        var endpoint = GetEndpoint(endpointIndex);
        await RunAsync(endpoint.Node, async (_, token) =>
        {
            await send(endpoint, token);
            if (readBack is not null && !_isControllerInLifeline)
            {
                await ReadBackAsync(endpoint, readBack, token);
            }
        }, cancellationToken);
    }

    /// <summary>Sets the Basic value of an endpoint, as <see cref="SendAsync"/> does, and reads it back.</summary>
    internal Task SetBasicLevelAsync(byte endpointIndex, byte level, CancellationToken cancellationToken) => SendAsync(endpointIndex,
        (endpoint, token) => endpoint.Basic.SetAsync(level, token),
        static (endpoint, token) => endpoint.Basic.GetAsync(token),
        cancellationToken);

    /// <summary>Sets the Multilevel Switch level of an endpoint, as <see cref="SendAsync"/> does, and reads it back.</summary>
    internal Task SetMultilevelSwitchLevelAsync(byte endpointIndex, byte level, CancellationToken cancellationToken) => SendAsync(endpointIndex,
        (endpoint, token) => endpoint.SwitchMultilevel.SetAsync(level, cancellationToken: token),
        static (endpoint, token) => endpoint.SwitchMultilevel.GetAsync(token),
        cancellationToken);

    private async Task RunAsync(ZWaveNode node, Func<ZWaveNode, CancellationToken, Task> request, CancellationToken cancellationToken)
    {
        using var wakeUpTimeout = node.ProtocolInfo.CanSleep ? new CancellationTokenSource(WakeUpTimeout, _hub.TimeProvider) : null;
        using var linked = wakeUpTimeout is null ? null : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, wakeUpTimeout.Token);
        try
        {
            await request(node, linked?.Token ?? cancellationToken);
        }
        catch (OperationCanceledException exception) when (wakeUpTimeout?.IsCancellationRequested == true && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Node {NodeId} did not wake up within {WakeUpTimeout.TotalMinutes} minutes.", exception);
        }
        catch (ZWaveTransmitException exception) when (node.Status == ZWaveNodeStatus.Dead)
        {
            throw new InvalidOperationException($"Node {NodeId} is presumed dead: {exception.Message}", exception);
        }
    }

    private async Task ReadBackAsync(ZWaveEndpoint endpoint, Func<ZWaveEndpoint, CancellationToken, Task> readBack, CancellationToken cancellationToken)
    {
        try
        {
            await readBack(endpoint, cancellationToken);
        }
        catch (ZWaveException exception)
        {
            // The node acknowledged the Set, so the operation succeeded; the value stays at its last report until the next one.
            _hub.Logger.LogDebug(exception, "Reading back the value of node {NodeId}, endpoint {Endpoint}, failed.", NodeId, endpoint.Index);
        }
    }

    private ZWaveNode GetNode()
    {
        var controller = _hub.Controller ?? throw new InvalidOperationException("The Z-Wave stick is not connected.");
        return controller.Nodes.TryGetValue((byte)NodeId, out var node)
            ? node
            : throw new InvalidOperationException($"Node {NodeId} is not in the network.");
    }

    private ZWaveEndpoint GetEndpoint(byte index)
    {
        foreach (var endpoint in GetNode().Endpoints)
        {
            if (endpoint.Index == index)
            {
                return endpoint;
            }
        }

        throw new InvalidOperationException($"Node {NodeId} has no endpoint {index}.");
    }
}
