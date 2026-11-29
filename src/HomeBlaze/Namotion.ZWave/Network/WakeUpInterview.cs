using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The static part of Wake Up on the root: the interval capabilities (version 2), the interval and its destination, and,
/// with <see cref="ZWaveControllerOptions.SetWakeUpDestination"/>, the controller as the destination, the only Set of the
/// interview.
/// </summary>
internal static class WakeUpInterview
{
    /// <summary>
    /// Returns the capability reports of Wake Up; none for a frequently listening node, which does not sleep. A missing
    /// report is left out. When the destination is another node and the node is active, sets the controller as the
    /// destination with the current interval, clamped to the capabilities unless it is 0, and reads the interval again.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a command.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<ImmutableArray<IZWaveCommand>> RunAsync(ZWaveNetwork network, ZWaveEndpoint root, CancellationToken cancellationToken)
    {
        var node = root.Node;
        if (node.ProtocolInfo.IsFrequentListening)
        {
            return [];
        }

        var capabilities = CommandEncoding.GetVersion(root, ZWaveCommandClassId.WakeUp) >= WakeUpIntervalCapabilitiesGet.MinimumVersion
            ? await InterviewRequests.GetOrNullAsync<WakeUpIntervalCapabilitiesReport>(root, new WakeUpIntervalCapabilitiesGet(), null, cancellationToken).ConfigureAwait(false)
            : null;
        var interval = await InterviewRequests.GetOrNullAsync<WakeUpIntervalReport>(root, new WakeUpIntervalGet(), null, cancellationToken).ConfigureAwait(false);
        if (interval is not null && interval.NodeId != network.OwnNodeId && network.Options.SetWakeUpDestination && network.IsActive(node))
        {
            var seconds = Clamp(interval.Seconds, capabilities);
            network.Logger.TryLog(
                LogLevel.Information,
                null,
                "Setting the wake-up destination of node {NodeId} from node {Destination} to the controller, with the interval {Seconds} s.",
                node.Id, interval.NodeId, seconds);
            await root.SendAsync(new WakeUpIntervalSet { Seconds = seconds, NodeId = network.OwnNodeId }, cancellationToken).ConfigureAwait(false);

            // The node acknowledged the Set, so without a new report its values are taken as set, as zwave-js does.
            interval = await InterviewRequests.GetOrNullAsync<WakeUpIntervalReport>(root, new WakeUpIntervalGet(), null, cancellationToken).ConfigureAwait(false)
                ?? interval with { Seconds = seconds, NodeId = network.OwnNodeId };
        }

        var reports = ImmutableArray.CreateBuilder<IZWaveCommand>(2);
        if (capabilities is not null)
        {
            reports.Add(capabilities);
        }

        if (interval is not null)
        {
            reports.Add(interval);
        }

        return reports.ToImmutable();
    }

    // Interval 0 (manual wake-up only) is kept, as zwave-js does. Inconsistent capabilities are ignored.
    private static uint Clamp(uint seconds, WakeUpIntervalCapabilitiesReport? capabilities) =>
        seconds == 0 || capabilities is null || capabilities.MinimumWakeUpIntervalSeconds > capabilities.MaximumWakeUpIntervalSeconds
            ? seconds
            : Math.Clamp(seconds, capabilities.MinimumWakeUpIntervalSeconds, capabilities.MaximumWakeUpIntervalSeconds);
}
