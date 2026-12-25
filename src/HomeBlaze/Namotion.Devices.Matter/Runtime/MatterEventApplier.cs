using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Clusters;
using Namotion.Matter;
using Namotion.Matter.Clusters;
using Namotion.Matter.Events;
using Namotion.Matter.Server;
using Namotion.Matter.Values;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>
/// Applies the controller's events to the subject tree, one at a time on the consumer of the event channel, so subject
/// updates never race each other. It only applies values and never waits on I/O.
/// </summary>
internal sealed class MatterEventApplier(MatterController controller, ILogger logger)
{
    // Replaced for each connection by the event consumer, which alone uses it.
    private MatterNodeRefresher? _refresher;

    /// <summary>Gets the refresher of the current or last connection, for tests.</summary>
    internal MatterNodeRefresher? Refresher => _refresher;

    /// <summary>Gets or sets the clock of event times and refresh retries; tests replace it before the controller starts.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>
    /// Connects, applies the node snapshot and then the buffered events in arrival order, until the connection ends
    /// with the error that closed it or the token is canceled. The checks of the Thread border router run as long as the
    /// connection.
    /// </summary>
    /// <param name="serverUrl">The URL of the Matter server.</param>
    /// <param name="threadBorderRouterUrl">The URL of the Thread border router, or null for none.</param>
    /// <param name="cancellationToken">Ends the connection.</param>
    public async Task RunAsync(Uri serverUrl, string? threadBorderRouterUrl, CancellationToken cancellationToken)
    {
        await using var connection = await ConnectAsync(serverUrl, cancellationToken);
        var nodes = await connection.StartListeningAsync(cancellationToken);
        using var refresher = new MatterNodeRefresher(controller, TimeProvider, logger);
        _refresher = refresher;

        // Started before the connection is published, so that a gate that sees the connection also sees its checks, and
        // stopped after it is withdrawn and before it is disposed.
        await using var threadBorderRouter = controller.ThreadBorderRouter.Start(connection, threadBorderRouterUrl, cancellationToken);
        try
        {
            controller.SetConnected(connection);
            ApplyNodes(nodes);
            controller.SetRunning();
            await foreach (var controllerEvent in connection.Events.ReadAllAsync(cancellationToken))
            {
                Apply(controllerEvent);
            }
        }
        finally
        {
            controller.ClearConnection();
        }
    }

    /// <exception cref="WebSocketException">The server refused the connection; for a missing socket file, the message names it.</exception>
    private async Task<MatterServerController> ConnectAsync(Uri serverUrl, CancellationToken cancellationToken)
    {
        try
        {
            return await MatterServerController.ConnectAsync(serverUrl, logger: logger, cancellationToken: cancellationToken);
        }
        catch (WebSocketException exception) when (MatterSocketUrl.TryGetPath(serverUrl, out var socketPath) && UnixSockets.IsMissing(exception))
        {
            // The socket client only reports that it could not connect. The new message says why, so its socket error
            // is logged only for debugging and not carried as the cause of the connection error.
            logger.LogDebug(exception, "The Matter server socket {Path} does not exist.", socketPath);
            throw new WebSocketException($"The socket {socketPath} does not exist. Start the Matter server (compose profile \"matter\").");
        }
    }

    /// <summary>
    /// Reconciles the full node list after connecting: missing nodes are created, removed ones dropped. A node that
    /// cannot be read is logged and left out.
    /// </summary>
    public void ApplyNodes(IReadOnlyList<Namotion.Matter.MatterNode> nodes)
    {
        var next = new Dictionary<ulong, MatterNode>(nodes.Count);
        foreach (var node in nodes)
        {
            try
            {
                next[node.NodeId] = Reconcile(controller.Nodes.GetValueOrDefault(node.NodeId), node);
            }
            catch (Exception exception) when (exception is FormatException or InvalidOperationException or OverflowException)
            {
                logger.LogWarning(exception, "Ignored Matter node {NodeId}, which could not be read.", node.NodeId);
            }
        }

        var previous = controller.Nodes;
        controller.Nodes = next;
        foreach (var subject in previous.Values)
        {
            if (!next.ContainsKey(subject.NodeId))
            {
                subject.CompleteEvents(logger);
            }
        }
    }

    /// <summary>
    /// Reports the connection ended: after a lost connection, the server information, the state of the Thread border
    /// router and the readings are cleared; on stopping, values keep their last state and only report disconnected, as
    /// the other integrations do.
    /// </summary>
    public void EndConnection(bool isStopping)
    {
        if (isStopping)
        {
            foreach (var node in controller.Nodes.Values)
            {
                MatterNodeReconciler.MarkDisconnected(node);
            }
        }
        else
        {
            controller.ApplyServerInfo(null);
            controller.ThreadBorderRouter.Clear();
            foreach (var node in controller.Nodes.Values)
            {
                MatterNodeReconciler.Disconnect(node);
            }
        }

        // Last, so that a reader that sees the controller disconnected also sees the nodes disconnected.
        controller.IsConnected = false;
    }

    /// <summary>Applies one event; an event that cannot be read is logged and skipped.</summary>
    public void Apply(MatterControllerEvent controllerEvent)
    {
        try
        {
            switch (controllerEvent)
            {
                case MatterAttributeUpdatedEvent update:
                    ApplyAttribute(update);
                    break;
                case MatterNodeEventReceivedEvent nodeEvent:
                    ApplyNodeEvent(nodeEvent);
                    break;
                case MatterNodeAddedEvent added:
                    ApplyNode(added.Node)?.ResetEventNumber();
                    break;
                case MatterNodeUpdatedEvent updated:
                    ApplyNode(updated.Node);
                    break;
                case MatterNodeRemovedEvent removed when controller.Nodes.TryGetValue(removed.NodeId, out var removedNode):
                    RemoveNode(removedNode);
                    break;
                case MatterServerInfoUpdatedEvent serverInfo:
                    controller.ApplyServerInfo(serverInfo.ServerInfo);
                    break;
            }
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException or OverflowException)
        {
            logger.LogWarning(exception, "Ignored a Matter event that could not be applied: {Event}.", controllerEvent);
        }
    }

    /// <summary>Gets the time of a Matter event: its timestamp when that is epoch time, else <paramref name="receivedAt"/>.</summary>
    /// <exception cref="FormatException">The epoch timestamp is outside <see cref="DateTimeOffset"/>.</exception>
    public static DateTimeOffset GetTimestamp(MatterNodeEventReceivedEvent nodeEvent, DateTimeOffset receivedAt)
        // Device uptime and server time do not say when the event happened.
        => nodeEvent.TimestampType == MatterEventTimestampType.Epoch ? MatterTime.FromPosixMilliseconds(nodeEvent.Timestamp) : receivedAt;

    /// <summary>Reconciles a node; returns the subject it already had, or null when the node is new.</summary>
    /// <remarks>A node that cannot be read is logged and left out, as in the snapshot, until an update of it can be read.</remarks>
    private MatterNode? ApplyNode(Namotion.Matter.MatterNode node)
    {
        var existing = controller.Nodes.GetValueOrDefault(node.NodeId);
        MatterNode subject;
        try
        {
            subject = Reconcile(existing, node);
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException or OverflowException)
        {
            logger.LogWarning(exception, "Ignored Matter node {NodeId}, which could not be read.", node.NodeId);
            if (existing is not null)
            {
                RemoveNode(existing);
            }

            return null;
        }

        if (existing is null)
        {
            controller.Nodes = new Dictionary<ulong, MatterNode>(controller.Nodes) { [node.NodeId] = subject };
        }

        return existing;
    }

    private void RemoveNode(MatterNode node)
    {
        controller.Nodes = controller.Nodes.Where(entry => entry.Key != node.NodeId).ToDictionary();
        node.CompleteEvents(logger);
    }

    private MatterNode Reconcile(MatterNode? subject, Namotion.Matter.MatterNode node)
    {
        subject ??= new MatterNode(controller, node.NodeId);
        MatterNodeReconciler.Reconcile(subject, node, controller.IsConnected, logger);
        return subject;
    }

    private void ApplyAttribute(MatterAttributeUpdatedEvent update)
    {
        if (!controller.Nodes.TryGetValue(update.NodeId, out var node) ||
            node.FindCluster(update.Path.Endpoint, update.Path.Cluster) is not { } cluster)
        {
            return;
        }

        var device = node.FindDevice(update.Path.Endpoint);
        var isAvailable = device?.IsConnected ?? node.IsConnected;

        // While unavailable, readings stay null; the snapshot that marks the device available again carries them.
        if (!isAvailable && !MatterNodeReconciler.IsIdentityCluster(update.Path.Cluster))
        {
            RefreshIfReachable(node, device);
            return;
        }

        cluster.ApplyAttribute(update.Path.Attribute, update.Value);
        if (device is not null && cluster is BridgedDeviceBasicInformationCluster bridged && update.Path.Attribute == BridgedDeviceBasicInformation.Attributes.Reachable)
        {
            ApplyReachable(node, device, bridged.Reachable != false);
        }
    }

    private void ApplyReachable(MatterNode node, MatterDevice device, bool isReachable)
    {
        if (isReachable)
        {
            RefreshIfReachable(node, device);
        }
        else
        {
            MatterNodeReconciler.Disconnect(device);
        }
    }

    /// <summary>
    /// Refreshes the node of a bridged device that is unavailable although it and its bridge are reachable: the server
    /// does not resend unchanged attributes of a device that is reachable again. A report of the device while it waits,
    /// such as after a failed refresh, requests it again. The node arrives as an update in the event channel, so this
    /// call does not wait for it.
    /// </summary>
    private void RefreshIfReachable(MatterNode node, MatterDevice? device)
    {
        if (device is { IsConnected: false } && node.IsConnected && IsReachable(device))
        {
            _refresher?.Request(node.NodeId);
        }
    }

    /// <summary>Gets whether no Bridged Device Basic Information of the device or its ancestors reports it unreachable.</summary>
    private static bool IsReachable(MatterDevice device)
    {
        for (var current = device; current is not null; current = current.ParentDevice)
        {
            if (current.OwnBridgedInformation?.Reachable == false)
            {
                return false;
            }
        }

        return true;
    }

    private void ApplyNodeEvent(MatterNodeEventReceivedEvent nodeEvent)
    {
        if (!controller.Nodes.TryGetValue(nodeEvent.NodeId, out var node) ||
            !node.TryAcceptEvent(nodeEvent.EventNumber) ||
            node.FindCluster(nodeEvent.Path.Endpoint, nodeEvent.Path.Cluster) is not { } cluster)
        {
            return;
        }

        var timestamp = GetTimestamp(nodeEvent, TimeProvider.GetUtcNow());
        if (cluster.ApplyEvent(nodeEvent, timestamp, logger) is { } matterEvent)
        {
            node.FindDevice(nodeEvent.Path.Endpoint)?.OnEvent(matterEvent, logger);
        }
    }
}
