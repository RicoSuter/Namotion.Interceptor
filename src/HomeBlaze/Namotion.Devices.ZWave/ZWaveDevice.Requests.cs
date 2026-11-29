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
    /// <exception cref="InvalidOperationException">The stick is not connected, the node is not in the network or presumed dead, or the endpoint is not available while the device is interviewed again.</exception>
    /// <exception cref="TimeoutException">A sleeping node did not wake up in time for the request.</exception>
    internal async Task SendAsync(byte endpointIndex, Func<ZWaveEndpoint, CancellationToken, Task> send, Func<ZWaveEndpoint, CancellationToken, Task>? readBack, CancellationToken cancellationToken)
    {
        var endpoint = GetEndpoint(endpointIndex);
        await RunAsync(endpoint.Node, async (node, token) =>
        {
            try
            {
                await send(endpoint, token);
            }
            catch (ArgumentOutOfRangeException exception) when (endpointIndex > 0 && IsInterviewedAgain(node, endpoint))
            {
                // Stopgap until the SDK rejects an endpoint that a reinterview discarded: until then, a request to it fails
                // to encode, as the node's Multi Channel version is not known again yet.
                throw CreateEndpointNotAvailableException(endpointIndex, exception);
            }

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

        throw CreateEndpointNotAvailableException(index, innerException: null);
    }

    private static bool IsInterviewedAgain(ZWaveNode node, ZWaveEndpoint endpoint) =>
        node.InterviewOutcome != ZWaveInterviewOutcome.Complete || !node.Endpoints.Contains(endpoint);

    private InvalidOperationException CreateEndpointNotAvailableException(byte index, Exception? innerException) =>
        new($"Endpoint {index} of node {NodeId} is not available while the device is interviewed again.", innerException);
}
