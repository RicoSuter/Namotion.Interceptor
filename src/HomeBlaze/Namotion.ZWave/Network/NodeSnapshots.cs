using System.Collections.Frozen;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.NodeCache;

namespace Namotion.ZWave.Network;

/// <summary>An endpoint's state as captured on the dispatch loop.</summary>
internal readonly record struct EndpointCapture(byte Index, EndpointState State);

/// <summary>A node's state as captured on the dispatch loop, turned into a <see cref="ZWaveNodeSnapshot"/> elsewhere.</summary>
internal sealed record NodeCapture(byte Id, NodeState State, ImmutableArray<EndpointCapture> Endpoints);

/// <summary>
/// Converts between the nodes of a network and the <see cref="ZWaveNetworkSnapshot"/> of the node cache. Capability
/// reports are stored as hexadecimal commands encoded in the latest version of their command class.
/// </summary>
internal static class NodeSnapshots
{
    private const byte MaximumEndpointIndex = 127;

    /// <summary>
    /// On the dispatch loop, or once the dispatch loop stopped: captures the state of every node except the controller's
    /// own, in node ID order, for a node in a reinterview its <see cref="NodeState.HeldCacheEntry"/>. Only references to the
    /// immutable states are taken, so the snapshot is built off the loop.
    /// </summary>
    public static ImmutableArray<NodeCapture> Capture(ZWaveNetwork network)
    {
        var nodes = ImmutableArray.CreateBuilder<NodeCapture>(network.Nodes.Count);
        foreach (var node in network.Nodes.Values.OrderBy(node => node.Id))
        {
            if (node.Id == network.OwnNodeId)
            {
                continue;
            }

            var state = node.State;
            nodes.Add(state.HeldCacheEntry ?? CaptureNode(node.Id, state));
        }

        return nodes.ToImmutable();
    }

    /// <summary>On the dispatch loop: captures a node's state and the current state of its endpoints.</summary>
    public static NodeCapture CaptureNode(byte nodeId, NodeState state)
    {
        var endpoints = ImmutableArray.CreateBuilder<EndpointCapture>(state.Endpoints.Length);
        foreach (var endpoint in state.Endpoints)
        {
            endpoints.Add(new EndpointCapture(endpoint.Index, endpoint.State));
        }

        return new NodeCapture(nodeId, state, endpoints.MoveToImmutable());
    }

    /// <summary>
    /// Creates the snapshot of captured nodes. A capability report that cannot be encoded is left out with a Warning, and
    /// its command class is stored as not interviewed at the <see cref="ZWaveInterviewStage.NodeInfo"/> stage at most, so
    /// the next connection asks for it again.
    /// </summary>
    public static ZWaveNetworkSnapshot Create(ImmutableArray<NodeCapture> nodes, ILogger logger)
    {
        var snapshots = ImmutableArray.CreateBuilder<ZWaveNodeSnapshot>(nodes.Length);
        foreach (var node in nodes)
        {
            snapshots.Add(CreateNode(node, logger));
        }

        return new ZWaveNetworkSnapshot(ZWaveNetworkSnapshot.CurrentFormatVersion, snapshots.MoveToImmutable());
    }

    private static ZWaveNodeSnapshot CreateNode(NodeCapture node, ILogger logger)
    {
        var stage = node.State.InterviewStage;
        var endpoints = ImmutableArray.CreateBuilder<ZWaveEndpointSnapshot>(node.Endpoints.Length);
        foreach (var endpoint in node.Endpoints)
        {
            endpoints.Add(CreateEndpoint(node, endpoint, logger, out var hasNotEncodedReports));
            if (hasNotEncodedReports && stage > ZWaveInterviewStage.NodeInfo)
            {
                stage = ZWaveInterviewStage.NodeInfo;
            }
        }

        return new ZWaveNodeSnapshot(node.Id, stage, node.State.ControllerProtocolInfo, endpoints.MoveToImmutable());
    }

    private static ZWaveEndpointSnapshot CreateEndpoint(NodeCapture node, EndpointCapture endpoint, ILogger logger, out bool hasNotEncodedReports)
    {
        var (index, state) = endpoint;
        HashSet<ZWaveCommandClassId>? notEncoded = null;
        var reports = ImmutableArray.CreateBuilder<string>(state.CapabilityReports.Length);
        foreach (var report in state.CapabilityReports)
        {
            if (TryEncode(report, out var hex))
            {
                reports.Add(hex);
            }
            else
            {
                logger.TryLog(LogLevel.Warning, null, "The {CommandClass} capability report of node {NodeId} endpoint {Endpoint} cannot be encoded for the node cache; it is interviewed again at the next connection.", report.CommandClass, node.Id, index);
                (notEncoded ??= []).Add(report.CommandClass);
            }
        }

        hasNotEncodedReports = notEncoded is not null;
        var commandClasses = state.CommandClasses
            .OrderBy(entry => entry.Key)
            .Select(entry => CreateCommandClass(entry.Key, entry.Value, entry.Value.IsInterviewed && notEncoded?.Contains(entry.Key) != true))
            .ToImmutableArray();
        var isRoot = index == 0;
        var protocolInfo = node.State.ProtocolInfo;
        return new ZWaveEndpointSnapshot(
            index,
            isRoot ? protocolInfo.BasicDeviceClass : (byte)0,
            isRoot ? protocolInfo.GenericDeviceClass : state.GenericDeviceClass,
            isRoot ? protocolInfo.SpecificDeviceClass : state.SpecificDeviceClass,
            commandClasses,
            reports.ToImmutable(),
            [.. state.RemovedCommandClasses.Order()]);
    }

    private static ZWaveCommandClassSnapshot CreateCommandClass(ZWaveCommandClassId id, CommandClassState state, bool isInterviewed) =>
        new(id, state.Version, state.IsSupported, state.IsControlled, isInterviewed, isInterviewed ? InterviewRevisions.Get(id) : 0);

    // The latest version can carry every decoded record, as later versions only append fields.
    private static bool TryEncode(IZWaveCommand report, out string hex)
    {
        try
        {
            hex = Convert.ToHexString(report.Encode(ZWaveCommandClasses.GetLatestVersion(report.CommandClass)));
            return true;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or InvalidOperationException)
        {
            hex = "";
            return false;
        }
    }

    /// <summary>
    /// On the dispatch loop: gives the node the stage, endpoints, command classes and capability reports of its snapshot
    /// and the device classes of its root endpoint and returns true, when the snapshot's protocol info equals the
    /// controller's reading of this connection and the snapshot is valid. Otherwise logs a
    /// Warning, leaves the node unchanged and returns false. A capability report that decodes to an
    /// <see cref="UnknownCommand"/> is left out, its command class is marked not interviewed and the stage is lowered to
    /// <see cref="ZWaveInterviewStage.NodeInfo"/>, so the interview asks for it again without the node information. The
    /// same applies to Wake Up when the interview would set the wake-up destination of the node, see
    /// <see cref="NeedsWakeUpDestination"/>, and to the lifeline command class when the interview would add the controller
    /// to the lifeline, see <see cref="LifelineInterview.FindCommandClassToConfigure"/>.
    /// </summary>
    public static bool TryRestore(ZWaveNetwork network, ZWaveNode node, ZWaveNodeSnapshot snapshot)
    {
        var logger = network.Logger;
        if (snapshot.ProtocolInfo is not null && snapshot.ProtocolInfo != node.State.ControllerProtocolInfo)
        {
            logger.TryLog(LogLevel.Warning, null, "The protocol info of node {NodeId} differs from the node cache; the node is interviewed again.", node.Id);
            return false;
        }

        var error = Validate(snapshot);
        if (error is not null)
        {
            logger.TryLog(LogLevel.Warning, null, "The node cache entry of node {NodeId} is broken ({Reason}); the node is interviewed again.", node.Id, error);
            return false;
        }

        var stage = snapshot.InterviewStage;
        var root = node.Endpoints[0];
        var endpoints = ImmutableArray.CreateBuilder<ZWaveEndpoint>(snapshot.Endpoints.Length);
        var states = new EndpointState[snapshot.Endpoints.Length];
        var needsStaticPart = false;
        foreach (var endpointSnapshot in snapshot.Endpoints)
        {
            var endpoint = endpointSnapshot.Index == 0 ? root : new ZWaveEndpoint(node, endpointSnapshot.Index);
            endpoint.State = states[endpoints.Count] = RestoreEndpointState(network, node, endpointSnapshot, out var endpointNeedsStaticPart);
            needsStaticPart |= endpointNeedsStaticPart;
            endpoints.Add(endpoint);
        }

        // After the endpoints, as they decide whether the lifeline needs an endpoint association.
        needsStaticPart |= MarkLifelineToConfigure(network, node, states);
        if (needsStaticPart && stage > ZWaveInterviewStage.NodeInfo)
        {
            stage = ZWaveInterviewStage.NodeInfo;
        }

        var rootSnapshot = snapshot.Endpoints[0];
        node.State = node.State with
        {
            ProtocolInfo = node.ProtocolInfo with
            {
                BasicDeviceClass = rootSnapshot.BasicDeviceClass,
                GenericDeviceClass = rootSnapshot.GenericDeviceClass,
                SpecificDeviceClass = rootSnapshot.SpecificDeviceClass
            },
            InterviewStage = stage > ZWaveInterviewStage.ProtocolInfo ? stage : ZWaveInterviewStage.ProtocolInfo,
            Endpoints = endpoints.MoveToImmutable()
        };

        // Before any handler can be subscribed, so without an event.
        node.State = node.State with { InterviewOutcome = InterviewOutcomes.Compute(node.State) };
        logger.TryLog(LogLevel.Debug, null, "Node {NodeId} was restored from the node cache at the interview stage {Stage}.", node.Id, node.InterviewStage);
        return true;
    }

    // Sets needsStaticPart when a command class was marked not interviewed, so that the interview asks for its static part.
    private static EndpointState RestoreEndpointState(ZWaveNetwork network, ZWaveNode node, ZWaveEndpointSnapshot endpointSnapshot, out bool needsStaticPart)
    {
        var state = CreateEndpointState(endpointSnapshot, out var hasDroppedReports);
        if (hasDroppedReports)
        {
            network.Logger.TryLog(LogLevel.Warning, null, "The node cache holds capability reports of node {NodeId} endpoint {Endpoint} this version does not know; they are interviewed again.", node.Id, endpointSnapshot.Index);
        }

        needsStaticPart = hasDroppedReports;
        foreach (var commandClass in endpointSnapshot.CommandClasses)
        {
            if (commandClass.IsInterviewed && commandClass.InterviewRevision != InterviewRevisions.Get(commandClass.Id))
            {
                network.Logger.TryLog(LogLevel.Debug, null, "The interview of {CommandClass} changed since the node cache entry of node {NodeId} endpoint {Endpoint} was written; it is interviewed again.", commandClass.Id, node.Id, endpointSnapshot.Index);
                state = state.WithoutInterviewed(commandClass.Id);
                needsStaticPart = true;
            }
        }

        if (endpointSnapshot.Index == 0 && NeedsWakeUpDestination(network, node, state))
        {
            network.Logger.TryLog(LogLevel.Debug, null, "The cached wake-up destination of node {NodeId} is another node; it is set at the node's next wake-up.", node.Id);
            state = state.WithoutInterviewed(ZWaveCommandClassId.WakeUp);
            needsStaticPart = true;
        }

        return state;
    }

    // Marks the lifeline command class of the restored root not interviewed when its static part would add the controller
    // to the cached lifeline, and returns whether it did; states holds the restored state of every endpoint, the root first.
    private static bool MarkLifelineToConfigure(ZWaveNetwork network, ZWaveNode node, EndpointState[] states)
    {
        if (LifelineInterview.FindCommandClassToConfigure(network, node, states[0], states.AsSpan(1)) is not { } commandClass)
        {
            return false;
        }

        network.Logger.TryLog(LogLevel.Debug, null, "The cached lifeline of node {NodeId} misses the controller; it is added at the node's next interview.", node.Id);
        node.Endpoints[0].State = states[0].WithoutInterviewed(commandClass);
        return true;
    }

    // As the static part of Wake Up would set the controller as the destination, it is interviewed again when the cache
    // holds another destination, such as one written while SetWakeUpDestination was off.
    private static bool NeedsWakeUpDestination(ZWaveNetwork network, ZWaveNode node, EndpointState root) =>
        network.Options.SetWakeUpDestination
        && network.IsActive(node)
        && root.CapabilityReports.OfType<WakeUpIntervalReport>().FirstOrDefault()?.NodeId is { } destination
        && destination != network.OwnNodeId;

    private static EndpointState CreateEndpointState(ZWaveEndpointSnapshot endpoint, out bool hasDroppedReports)
    {
        var commandClasses = endpoint.CommandClasses.ToDictionary(
            commandClass => commandClass.Id,
            commandClass => new CommandClassState(commandClass.Version, commandClass.IsSupported, commandClass.IsControlled, commandClass.IsInterviewed));
        var reports = ImmutableArray.CreateBuilder<IZWaveCommand>(endpoint.CapabilityReports.Length);
        hasDroppedReports = false;
        foreach (var hex in endpoint.CapabilityReports)
        {
            var report = ZWaveCommandDecoder.Decode(Convert.FromHexString(hex));
            if (report is UnknownCommand unknown)
            {
                hasDroppedReports = true;
                if (commandClasses.TryGetValue(unknown.CommandClass, out var state))
                {
                    commandClasses[unknown.CommandClass] = state with { IsInterviewed = false };
                }
            }
            else
            {
                reports.Add(report);
            }
        }

        var isRoot = endpoint.Index == 0;
        return EndpointState.Create(commandClasses) with
        {
            CapabilityReports = reports.ToImmutable(),
            GenericDeviceClass = isRoot ? (byte)0 : endpoint.GenericDeviceClass,
            SpecificDeviceClass = isRoot ? (byte)0 : endpoint.SpecificDeviceClass,
            RemovedCommandClasses = endpoint.RemovedCommandClasses.ToFrozenSet()
        };
    }

    // The snapshot comes from a file, so nothing may be assumed; returns why it is broken, or null.
    private static string? Validate(ZWaveNodeSnapshot snapshot)
    {
        if (snapshot.ProtocolInfo is null)
        {
            return "no protocol info";
        }

        if (snapshot.InterviewStage is < ZWaveInterviewStage.None or > ZWaveInterviewStage.Complete)
        {
            return "unknown interview stage";
        }

        if (snapshot.Endpoints.IsDefaultOrEmpty)
        {
            return "no endpoints";
        }

        if (snapshot.Endpoints[0] is { GenericDeviceClass: 0 })
        {
            return "no device classes of the root";
        }

        var previousIndex = -1;
        foreach (var endpoint in snapshot.Endpoints)
        {
            var error = ValidateEndpoint(endpoint, previousIndex);
            if (error is not null)
            {
                return error;
            }

            previousIndex = endpoint.Index;
        }

        return null;
    }

    private static string? ValidateEndpoint(ZWaveEndpointSnapshot? endpoint, int previousIndex)
    {
        if (endpoint is null || !IsInOrder(endpoint, previousIndex))
        {
            return "endpoints not in ascending index order from 0";
        }

        return endpoint.CommandClasses.IsDefault || endpoint.CapabilityReports.IsDefault || endpoint.RemovedCommandClasses.IsDefault
            ? "missing endpoint list"
            : ValidateEntries(endpoint);
    }

    // The root first, then strictly ascending Multi Channel indexes.
    private static bool IsInOrder(ZWaveEndpointSnapshot endpoint, int previousIndex) =>
        previousIndex < 0 ? endpoint.Index == 0 : endpoint.Index > previousIndex && endpoint.Index <= MaximumEndpointIndex;

    private static string? ValidateEntries(ZWaveEndpointSnapshot endpoint)
    {
        var ids = new HashSet<ZWaveCommandClassId>();
        if (endpoint.CommandClasses.Any(commandClass => commandClass is null || !ids.Add(commandClass.Id)))
        {
            return "duplicate command class";
        }

        return endpoint.CapabilityReports.All(IsHex) ? null : "capability report not hexadecimal";
    }

    private static bool IsHex(string? value) =>
        value is { Length: > 0 } && value.Length % 2 == 0 && value.All(char.IsAsciiHexDigit);
}
