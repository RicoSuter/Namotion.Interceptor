using System.Collections.Immutable;
using System.Globalization;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

public partial class ZWaveHub
{
    // Held by every SDK handler that changes devices and by the background service while it subscribes and binds, so that
    // the devices change on one thread at a time and no event raised between the subscription and the bind is lost. It is
    // never held across an await, and nothing under it does I/O or waits for the SDK: a handler that waited for the dispatch
    // loop it runs on, or a bind that waited for a handler, would deadlock.
    private readonly Lock _dispatchLock = new();

    /// <summary>
    /// Gets the name of a node for a text, such as "Hallway Plug (3)": "Controller" for the own node, the device's title
    /// with the node ID, "Node 7 (hidden)", "Node 7 (not in network)" or "Node 7". Reads only tracked properties, so that a
    /// derived property that calls it changes with the names.
    /// </summary>
    internal string GetNodeName(int nodeId)
    {
        if (nodeId == OwnNodeId)
        {
            return "Controller";
        }

        if (Devices.TryGetValue(nodeId, out var device))
        {
            return GetDeviceName(device.Title, nodeId);
        }

        if (!NetworkNodeIds.Contains(nodeId))
        {
            return $"Node {nodeId} (not in network)";
        }

        return GetDeviceConfiguration(nodeId)?.IsHidden == true ? $"Node {nodeId} (hidden)" : $"Node {nodeId}";
    }

    private static string GetDeviceName(string? title, int nodeId)
    {
        if (title is null)
        {
            return $"Node {nodeId}";
        }

        // The default title "Node 7" and the title "Model (7)" name the node ID already; compared on the stack, so that only
        // the result is allocated.
        Span<char> buffer = stackalloc char[32];
        var namesNodeId =
            (buffer.TryWrite(CultureInfo.InvariantCulture, $" ({nodeId})", out var written) && title.AsSpan().EndsWith(buffer[..written], StringComparison.Ordinal)) ||
            (buffer.TryWrite(CultureInfo.InvariantCulture, $"Node {nodeId}", out written) && title.AsSpan().SequenceEqual(buffer[..written]));
        return namesNodeId ? title : $"{title} ({nodeId})";
    }

    // Runs under _dispatchLock. Keeps the device of each node that is still in the network, and disposes the devices of
    // nodes that left it or are hidden now.
    private void BindDevices(ZWaveController controller, ImmutableArray<byte> hiddenNodeIds)
    {
        var existing = Devices;
        var devices = new Dictionary<int, ZWaveDevice>();
        foreach (var node in controller.Nodes.Values.OrderBy(node => node.Id))
        {
            if (node.Id == controller.OwnNodeId || hiddenNodeIds.Contains(node.Id))
            {
                continue;
            }

            var device = existing.TryGetValue(node.Id, out var known) ? known : new ZWaveDevice(this, node.Id);
            device.Bind(node);
            devices[node.Id] = device;
        }

        // New at each connect, so that an observer that always throws would otherwise end every connection.
        TryRun(() => NetworkNodeIds = [.. controller.Nodes.Keys.Where(nodeId => nodeId != controller.OwnNodeId).Select(nodeId => (int)nodeId).Order()]);
        var removed = existing.Values.Where(device => !devices.ContainsKey(device.NodeId)).ToList();
        if (removed.Count > 0 || devices.Count != existing.Count)
        {
            TryRun(() => Devices = devices);
        }

        foreach (var device in removed)
        {
            device.Dispose();
        }
    }

    // Runs in the background service while no handler is subscribed. Its node ID may mean another device at the next bind,
    // which then creates a new instance.
    private void RemoveDevice(int nodeId)
    {
        if (Devices.TryGetValue(nodeId, out var device))
        {
            TryRun(() => Devices = Devices.Where(entry => entry.Key != nodeId).ToDictionary());
            TryRun(device.Dispose);
        }
    }

    // Runs in the background service while no handler is subscribed.
    private void RemoveDevices()
    {
        var removed = Devices;
        TryRun(() => Devices = []);
        TryRun(() => NetworkNodeIds = []);
        foreach (var device in removed.Values)
        {
            device.Dispose();
        }
    }

    private void Subscribe(ZWaveController controller)
    {
        controller.NodeAdded += OnNodeAdded;
        controller.NetworkManagementStateChanged += OnNetworkManagementStateChanged;
        controller.CommandReceived += OnCommandReceived;
        controller.NodeStatusChanged += OnNodeStatusChanged;
        controller.InterviewStageChanged += OnInterviewStageChanged;
        controller.InterviewOutcomeChanged += OnInterviewOutcomeChanged;
        controller.LinkStatisticsChanged += OnLinkStatisticsChanged;
    }

    private void Unsubscribe(ZWaveController controller)
    {
        controller.NodeAdded -= OnNodeAdded;
        controller.NetworkManagementStateChanged -= OnNetworkManagementStateChanged;
        controller.CommandReceived -= OnCommandReceived;
        controller.NodeStatusChanged -= OnNodeStatusChanged;
        controller.InterviewStageChanged -= OnInterviewStageChanged;
        controller.InterviewOutcomeChanged -= OnInterviewOutcomeChanged;
        controller.LinkStatisticsChanged -= OnLinkStatisticsChanged;
    }

    // The handlers run on the SDK's dispatch loop, one at a time; they never wait for an SDK request or a save. An added
    // node is always new, and it has no event before this one.
    private void OnNodeAdded(object? sender, ZWaveNodeAddedEventArgs eventArgs)
    {
        lock (_dispatchLock)
        {
            var node = eventArgs.Node;
            var device = new ZWaveDevice(this, node.Id) { IsBeingSetUp = true };
            device.Bind(node);
            TryRun(() => Devices = new Dictionary<int, ZWaveDevice>(Devices) { [node.Id] = device });
            TryRun(() => NetworkNodeIds = [.. NetworkNodeIds.Append(node.Id).Order()]);
        }
    }

    private void OnCommandReceived(object? sender, ZWaveCommandReceivedEventArgs eventArgs)
    {
        lock (_dispatchLock)
        {
            if (Devices.TryGetValue(eventArgs.Node.Id, out var device))
            {
                device.RefreshState(eventArgs.Node);
                device.ApplyCommand(eventArgs.Received, TimeProvider.GetUtcNow());
            }
        }
    }

    private void OnNodeStatusChanged(object? sender, ZWaveNodeStatusChangedEventArgs eventArgs) => RefreshDevice(eventArgs.Node);

    private void OnInterviewStageChanged(object? sender, ZWaveInterviewStageChangedEventArgs eventArgs) => RefreshDevice(eventArgs.Node);

    private void OnInterviewOutcomeChanged(object? sender, ZWaveInterviewOutcomeChangedEventArgs eventArgs)
    {
        if (eventArgs.Outcome != ZWaveInterviewOutcome.Complete)
        {
            RefreshDevice(eventArgs.Node);
            return;
        }

        lock (_dispatchLock)
        {
            if (Devices.TryGetValue(eventArgs.Node.Id, out var device))
            {
                device.Complete(eventArgs.Node);
            }
        }
    }

    private void OnLinkStatisticsChanged(object? sender, ZWaveLinkStatisticsChangedEventArgs eventArgs)
    {
        lock (_dispatchLock)
        {
            if (eventArgs.Node.LinkStatistics is { } statistics &&
                Devices.TryGetValue(eventArgs.Node.Id, out var device))
            {
                device.ApplyLinkStatistics(statistics);
            }
        }
    }

    private void RefreshDevice(ZWaveNode node)
    {
        lock (_dispatchLock)
        {
            if (Devices.TryGetValue(node.Id, out var device))
            {
                device.RefreshState(node);
            }
        }
    }
}
