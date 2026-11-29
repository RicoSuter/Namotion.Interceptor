using System.Collections.Immutable;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

public partial class ZWaveHub
{
    // Held by every SDK handler and by the background service while it subscribes and binds, so that the devices change on
    // one thread at a time and no event raised between the subscription and the bind is lost. It is never held across an
    // await, and nothing under it does I/O or waits for the SDK: a handler that waited for the dispatch loop it runs on, or
    // a bind that waited for a handler, would deadlock.
    private readonly Lock _dispatchLock = new();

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

        NetworkNodeIds = [.. controller.Nodes.Keys.Where(nodeId => nodeId != controller.OwnNodeId).Select(nodeId => (int)nodeId).Order()];
        var removed = existing.Values.Where(device => !devices.ContainsKey(device.NodeId)).ToList();
        if (removed.Count > 0 || devices.Count != existing.Count)
        {
            Devices = devices;
        }

        foreach (var device in removed)
        {
            device.Dispose();
        }
    }

    // Runs in the background service while no handler is subscribed.
    private void RemoveDevices()
    {
        var removed = Devices;
        Devices = [];
        NetworkNodeIds = [];
        foreach (var device in removed.Values)
        {
            device.Dispose();
        }
    }

    private void Subscribe(ZWaveController controller)
    {
        controller.CommandReceived += OnCommandReceived;
        controller.NodeStatusChanged += OnNodeStatusChanged;
        controller.InterviewStageChanged += OnInterviewStageChanged;
        controller.InterviewOutcomeChanged += OnInterviewOutcomeChanged;
    }

    private void Unsubscribe(ZWaveController controller)
    {
        controller.CommandReceived -= OnCommandReceived;
        controller.NodeStatusChanged -= OnNodeStatusChanged;
        controller.InterviewStageChanged -= OnInterviewStageChanged;
        controller.InterviewOutcomeChanged -= OnInterviewOutcomeChanged;
    }

    // The handlers run on the SDK's dispatch loop, one at a time; they never wait for an SDK request.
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

    private void OnNodeStatusChanged(object? sender, ZWaveNodeStatusChangedEventArgs eventArgs)
    {
        lock (_dispatchLock)
        {
            if (Devices.TryGetValue(eventArgs.Node.Id, out var device))
            {
                device.RefreshState(eventArgs.Node);
            }
        }
    }

    private void OnInterviewStageChanged(object? sender, ZWaveInterviewStageChangedEventArgs eventArgs)
    {
        lock (_dispatchLock)
        {
            if (Devices.TryGetValue(eventArgs.Node.Id, out var device))
            {
                device.RefreshState(eventArgs.Node);
            }
        }
    }

    private void OnInterviewOutcomeChanged(object? sender, ZWaveInterviewOutcomeChangedEventArgs eventArgs)
    {
        lock (_dispatchLock)
        {
            if (!Devices.TryGetValue(eventArgs.Node.Id, out var device))
            {
                return;
            }

            if (eventArgs.Outcome == ZWaveInterviewOutcome.Complete)
            {
                device.Complete(eventArgs.Node);
            }
            else
            {
                device.RefreshState(eventArgs.Node);
            }
        }
    }
}
