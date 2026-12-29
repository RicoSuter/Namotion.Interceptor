using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Applies the frames the controller sends on its own, on the dispatch loop: a received command updates its node's status,
/// completes the node's waiting Get and raises <see cref="ZWaveNode.CommandReceived"/> and
/// <see cref="ZWaveController.CommandReceived"/>; a supervised command is answered with a Supervision Report before any
/// event is raised; a node information frame adds its command classes to the root endpoint, a Wake Up Notification adds
/// Wake Up when the root did not advertise it, and a Wake Up Interval Report of the root replaces its capability report. The
/// callbacks of adding and removing go to <see cref="NetworkManagement"/>.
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
                    _network.OnFrameReceived(node, isWakeUpSignal: true);
                }

                break;

            case FunctionId.AddNodeToNetwork or FunctionId.RemoveNodeFromNetwork:
                _network.Management.HandleCallback(frame);
                break;
        }
    }

    private void HandleCommand(byte sourceNodeId, ReadOnlySpan<byte> command)
    {
        if (!_network.Nodes.TryGetValue(sourceNodeId, out var node))
        {
            // During the connect, before the nodes are known, a command of any node is expected.
            var level = _network.AreNodesInitialized ? _unknownNodeWarnings.TakeLevel() : LogLevel.Debug;
            _logger.TryLog(level, null, "Received a command from node {NodeId}, which is not in the network.", sourceNodeId);
            return;
        }

        var received = ZWaveEncapsulation.Decode(command);
        SendSupervisionAnswers(node, received);
        AddWakeUpOnNotification(node, received);
        UpdateWakeUpInterval(node, received);
        _network.OnFrameReceived(node, isWakeUpSignal: received.Any(IsWakeUpSignal));
        foreach (var item in received)
        {
            if (item.Command is UnknownCommand unknown)
            {
                LogUnknownCommand(node, item.Endpoint, unknown);
            }

            node.Link?.OnReceived(item.Command is UnknownCommand { Reason: UnknownCommandReason.Malformed });
            node.SendQueue.CompleteWaiter(item);
            var args = new ZWaveCommandReceivedEventArgs(node, item);
            node.OnCommandReceived(args);
            _controller.OnCommandReceived(args);
        }
    }

    // Straight to the driver's immediate lane, not through the node's queue: an answer is a reply the device waits for, so it
    // must not wait behind a Get's report wait, the node's queued requests or other nodes' transactions. Not awaited, so the
    // dispatch loop never waits for the radio.
    private void SendSupervisionAnswers(ZWaveNode node, ImmutableArray<ZWaveReceivedCommand> received)
    {
        if (!_network.IsActive(node) || !IsSupervised(received))
        {
            return;
        }

        foreach (var answer in ZWaveEncapsulation.CreateSupervisionAnswers(received))
        {
            _ = SendAnswerAsync(node, answer);
        }
    }

    // Checked first, as creating the answers allocates also for a frame without Supervision.
    private static bool IsSupervised(ImmutableArray<ZWaveReceivedCommand> received)
    {
        foreach (var item in received)
        {
            if (item.Supervision is not null)
            {
                return true;
            }
        }

        return false;
    }

    // Never faults, as nobody observes the task: an encoding error is logged like a failed transmission.
    private async Task SendAnswerAsync(ZWaveNode node, ZWaveSupervisionAnswer answer)
    {
        try
        {
            var bytes = CommandEncoding.EncodeSupervisionAnswer(node, answer);
            var attempts = _network.Options.SendDataAttempts;
            var attempt = 0;
            SendDataResult result;
            do
            {
                result = await _network.Driver.SendDataAsync(node.Id, bytes, CommandEncoding.DefaultTransmitOptions, immediate: true, _network.Stopping).ConfigureAwait(false);
                attempt++;
                if (result.IsAccepted && node.Link is not null)
                {
                    PostTransmitted(node, result);
                }
            }
            while (result.IsAccepted && result.TransmitStatus != ZWaveTransmitStatus.Ok && attempt < attempts);

            if (!result.IsAccepted)
            {
                LogAnswerFailure(node, answer, "the controller did not accept it", null);
            }
            else if (result.TransmitStatus != ZWaveTransmitStatus.Ok)
            {
                LogAnswerFailure(node, answer, $"the controller reported {result.TransmitStatus} for {attempt} attempts", null);
            }
        }
        catch (Exception exception) when (_network.IsStoppedException(exception))
        {
            // The connection failure is reported where the network stops.
        }
        catch (Exception exception)
        {
            LogAnswerFailure(node, answer, exception.Message, exception);
        }
    }

    // Posted, not awaited, so that a retry does not wait for the dispatch loop. A method of its own, so that the closure is
    // allocated only when the attempt is counted, not per attempt of the async loop.
    // A NoAck of a node that can sleep and is asleep is not counted: it missed the answer because it sleeps.
    private void PostTransmitted(ZWaveNode node, SendDataResult result) =>
        _network.TryPost(() =>
        {
            if (result.TransmitStatus != ZWaveTransmitStatus.NoAck || !node.ProtocolInfo.CanSleep || node.Status != ZWaveNodeStatus.Asleep)
            {
                node.Link!.OnTransmitted(result);
            }
        });

    private void LogAnswerFailure(ZWaveNode node, ZWaveSupervisionAnswer answer, string reason, Exception? exception)
    {
        _logger.TryLog(
            node.Warnings.TakeLevel(),
            exception,
            "Sending the Supervision Report of session {SessionId} to node {NodeId} endpoint {Endpoint} failed: {Reason}.",
            answer.Report.SessionId, node.Id, answer.Endpoint, reason);
    }

    // Before the status update, so that a status change handler sees the command class. As in zwave-js, a node that did not
    // advertise Wake Up gets it in version 1.
    private static void AddWakeUpOnNotification(ZWaveNode node, ImmutableArray<ZWaveReceivedCommand> received)
    {
        var root = node.Endpoints[0];
        if (!root.Supports(ZWaveCommandClassId.WakeUp) && received.Any(static item => item is { Endpoint: 0, Command: WakeUpNotification }))
        {
            root.State = root.State.WithSupportedCommandClass(ZWaveCommandClassId.WakeUp, WakeUpNotification.MinimumVersion);
        }
    }

    // Before the events, so that a handler sees the interval the report carries; the interview's reports change nothing
    // until the static part of Wake Up was interviewed.
    private void UpdateWakeUpInterval(ZWaveNode node, ImmutableArray<ZWaveReceivedCommand> received)
    {
        foreach (var item in received)
        {
            if (item is { Endpoint: 0, Command: WakeUpIntervalReport report })
            {
                var root = node.Endpoints[0];
                var state = root.State;
                root.State = state.WithWakeUpInterval(report);
                if (!ReferenceEquals(state, root.State))
                {
                    _network.RequestNodeCacheSave();
                }
            }
        }
    }

    // A node that queries us or announces its wake-up is listening; a plain report from a sleeping node is no proof of that.
    // As in zwave-js, a query is a command whose name ends in "Get"; no report's name does.
    private static bool IsWakeUpSignal(ZWaveReceivedCommand received) =>
        received.Command is WakeUpNotification || received.Command.GetType().Name.EndsWith("Get", StringComparison.Ordinal);

    private void LogUnknownCommand(ZWaveNode node, byte endpoint, UnknownCommand unknown)
    {
        _logger.TryLog(
            node.Warnings.TakeLevel(),
            null,
            "Node {NodeId} sent an unknown command 0x{CommandClass:X2} 0x{Command:X2} ({Reason}) from endpoint {Endpoint}.",
            node.Id, (byte)unknown.CommandClass, unknown.Command, unknown.Reason, endpoint);
    }
}
