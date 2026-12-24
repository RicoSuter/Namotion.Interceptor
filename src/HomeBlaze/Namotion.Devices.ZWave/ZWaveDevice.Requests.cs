using Microsoft.Extensions.Logging;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

public partial class ZWaveDevice
{
    /// <summary>
    /// Sends a request to an endpoint and reads the value back unless the node reports through its lifeline. A request to a
    /// node that can sleep waits at most <see cref="WakeUpTimeout"/> for its wake-up. A failed read-back is logged and does
    /// not fail the request, as the node acknowledged it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, the stick is not connected, the node is not in the network or presumed dead, or the endpoint is not available, as a reinterview set it aside or the node no longer has it.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while the request ran, as it reconnected or stopped.</exception>
    /// <exception cref="TimeoutException">A sleeping node did not wake up in time for the request.</exception>
    internal async Task SendAsync(byte endpointIndex, Func<ZWaveEndpoint, CancellationToken, Task> send, Func<ZWaveEndpoint, CancellationToken, Task>? readBack, CancellationToken cancellationToken)
    {
        var endpoint = GetEndpoint(endpointIndex);
        await RunAsync(endpoint.Node, async (_, token) =>
        {
            await send(endpoint, token);
            if (readBack is not null && !_isControllerInLifeline)
            {
                await ReadBackAsync(endpoint, readBack, token, cancellationToken);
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

    /// <summary>Throws when the hub removed the device.</summary>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub.</exception>
    internal void ThrowIfNotInHub()
    {
        if (!IsInHub)
        {
            throw new InvalidOperationException($"Device {NodeId} is no longer part of the hub.");
        }
    }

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

    // The read-back shares the request's wake-up timeout, but only the caller's cancellation fails the operation.
    private async Task ReadBackAsync(ZWaveEndpoint endpoint, Func<ZWaveEndpoint, CancellationToken, Task> readBack, CancellationToken token, CancellationToken callerToken)
    {
        try
        {
            await readBack(endpoint, token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !callerToken.IsCancellationRequested)
        {
            // The node acknowledged the Set, so the operation succeeded; the value stays at its last report until the next one.
            _hub.Logger.LogInformation(exception, "Reading back the value of node {NodeId}, endpoint {Endpoint}, failed.", NodeId, endpoint.Index);
        }
    }

    // Every request starts here and uses only the node returned, also for its read-back, so it fails with the controller
    // it started on instead of continuing on the next one. The hub removes devices only while it has no controller, and
    // adds one to a connection only once its node is in the controller's Nodes, so a controller read before the device was
    // found in the hub belongs to the device's network and includes its node. Within one controller, an ID always means the
    // same node, so it doesn't matter when the node is looked up. Read the other way around, the hub could remove the
    // device and connect to another network, or to a network where the node ID was reused, in between.
    private ZWaveNode GetNode() => GetControllerAndNode().Node;

    private (ZWaveController Controller, ZWaveNode Node) GetControllerAndNode()
    {
        var controller = _hub.Controller;
        ThrowIfNotInHub();
        if (controller is null)
        {
            throw new InvalidOperationException("The Z-Wave stick is not connected.");
        }

        return controller.Nodes.TryGetValue((byte)NodeId, out var node)
            ? (controller, node)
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

        throw new InvalidOperationException($"Endpoint {index} of node {NodeId} is not available: a reinterview set it aside, or the node no longer has it.");
    }
}
