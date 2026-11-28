using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Applies the frames the controller sends on its own, on the dispatch loop: a received command updates its node's status,
/// completes the node's waiting Get and raises <see cref="ZWaveNode.ReportReceived"/> and
/// <see cref="ZWaveController.ReportReceived"/>; a node information frame adds its command classes to the root endpoint.
/// </summary>
internal sealed class FrameHandler
{
    private readonly ZWaveNetwork _network;
    private readonly ZWaveController _controller;
    private readonly ILogger _logger;
    private readonly WarningLimiter _unknownNodeWarnings;

    public FrameHandler(ZWaveNetwork network, ZWaveController controller)
    {
        _network = network;
        _controller = controller;
        _logger = network.Logger;
        _unknownNodeWarnings = new WarningLimiter(network.Options.TimeProvider, WarningLimiter.OneMinute);
    }

    /// <summary>On the dispatch loop: applies one frame of the controller's unsolicited frames.</summary>
    public void Handle(DataFrame frame)
    {
        if (_logger.TryIsEnabled(LogLevel.Trace))
        {
            _logger.TryLog(LogLevel.Trace, null, "Received function 0x{Function:X2}: {Payload}.", frame.Function, Convert.ToHexString(frame.Payload));
        }

        switch (frame.Function)
        {
            case FunctionId.ApplicationCommandHandler or FunctionId.ApplicationCommandHandlerBridge:
                if (ApplicationFrames.TryParseApplicationCommand(frame, out var sourceNodeId, out var command))
                {
                    HandleCommand(sourceNodeId, command.Span);
                }

                break;

            case FunctionId.ApplicationUpdate:
                if (ApplicationFrames.TryParseNodeInformation(frame.Payload, out var information) && _network.Nodes.TryGetValue(information.NodeId, out var node))
                {
                    // Merged first, so that a status change handler sees the command classes.
                    var root = node.Endpoints[0];
                    root.State = root.State.WithCommandClasses(information.CommandClasses);
                    _network.OnFrameReceived(node, marksAwake: true);
                }

                break;
        }
    }

    private void HandleCommand(byte sourceNodeId, ReadOnlySpan<byte> command)
    {
        if (!_network.Nodes.TryGetValue(sourceNodeId, out var node))
        {
            var level = _unknownNodeWarnings.TryTake() ? LogLevel.Warning : LogLevel.Debug;
            _logger.TryLog(level, null, "Received a command from node {NodeId}, which is not in the network.", sourceNodeId);
            return;
        }

        var received = ZWaveEncapsulation.Decode(command);
        _network.OnFrameReceived(node, marksAwake: received.Any(IsWakeUpSignal));
        foreach (var item in received)
        {
            if (item.Command is UnknownCommand unknown)
            {
                LogUnknownCommand(node, item.Endpoint, unknown);
            }

            node.SendQueue.CompleteWaiter(item);
            var args = new ZWaveReportEventArgs(node, item);
            node.OnReportReceived(args, _logger);
            _controller.OnReportReceived(args);
        }
    }

    // A node that queries us or announces its wake-up is listening; a plain report from a sleeping node is no proof of that.
    // As in zwave-js, a query is a command whose name ends in "Get"; no report's name does.
    private static bool IsWakeUpSignal(ZWaveReceivedCommand received) =>
        received.Command is WakeUpNotification || received.Command.GetType().Name.EndsWith("Get", StringComparison.Ordinal);

    private void LogUnknownCommand(ZWaveNode node, byte endpoint, UnknownCommand unknown)
    {
        var level = node.Warnings.TryTake() ? LogLevel.Warning : LogLevel.Debug;
        _logger.TryLog(
            level,
            null,
            "Node {NodeId} sent an unknown command 0x{CommandClass:X2} 0x{Command:X2} ({Reason}) from endpoint {Endpoint}.",
            node.Id, (byte)unknown.CommandClass, unknown.Command, unknown.Reason, endpoint);
    }
}
