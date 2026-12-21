using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Gives an added node its route to the controller, for a node that reports on its own and has no direct contact.
/// </summary>
internal static class SucReturnRoute
{
    /// <summary>
    /// Deletes and then assigns the SUC return route of the node, when the controller is the SUC and supports both. A
    /// failure is logged and not thrown, and the route is still assigned when deleting it failed. Returns false when the
    /// route could not be assigned.
    /// </summary>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<bool> SetAsync(ZWaveNetwork network, byte nodeId, CancellationToken cancellationToken)
    {
        var info = network.Info;
        if (!info.Capabilities.HasFlag(ZWaveControllerCapabilities.Suc)
            || !info.SerialApiCapabilities.Supports(FunctionId.DeleteSucReturnRoute)
            || !info.SerialApiCapabilities.Supports(FunctionId.AssignSucReturnRoute))
        {
            network.Logger.TryLog(LogLevel.Debug, null, "Node {NodeId} gets no SUC return route, as the controller is not the SUC or does not support it.", nodeId);
            return true;
        }

        await SendAsync(network, FunctionId.DeleteSucReturnRoute, nodeId, cancellationToken).ConfigureAwait(false);
        return await SendAsync(network, FunctionId.AssignSucReturnRoute, nodeId, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> SendAsync(ZWaveNetwork network, byte function, byte nodeId, CancellationToken cancellationToken)
    {
        string reason;
        try
        {
            var callback = await network.Driver.SendCallbackRequestAsync(function, new[] { nodeId }, SerialApiCallback.SucReturnRoute, immediate: false, cancellationToken).ConfigureAwait(false);
            if (callback is { } frame && SerialApiCallback.IsTransmitted(frame))
            {
                return true;
            }

            reason = callback is { } failed ? $"status {failed.Payload[1]}" : "the controller refused it";
        }
        catch (Exception exception) when (exception is ZWaveTimeoutException or ZWaveControllerException)
        {
            reason = exception.Message;
        }

        network.Logger.TryLog(LogLevel.Warning, null, "Function 0x{Function:X2} for the SUC return route of node {NodeId} failed: {Reason}.", function, nodeId, reason);
        return false;
    }
}
