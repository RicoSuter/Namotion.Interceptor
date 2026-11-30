using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

internal static class CommandEncoding
{
    /// <summary>ACK, auto route and explore, as zwave-js sends commands.</summary>
    public const byte DefaultTransmitOptions = 0x25;

    /// <summary>ACK only: a ping should not make the controller search routes for seconds.</summary>
    public const byte PingTransmitOptions = 0x01;

    /// <summary>
    /// Encodes a command for an endpoint in <see cref="GetEncodingVersion(ZWaveEndpoint, ZWaveCommandClassId)"/>, wrapped
    /// for an endpoint above 0 in the node's Multi Channel version, or in Multi Channel while that version is not known.
    /// </summary>
    /// <exception cref="InvalidOperationException">The endpoint is not in <see cref="ZWaveNode.Endpoints"/>; or the command's parameters are inconsistent, see <see cref="IZWaveCommand.EncodePayload"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The command needs a later version than the endpoint reported, or a value does not fit.</exception>
    public static byte[] Encode(ZWaveEndpoint endpoint, IZWaveCommand command)
    {
        var state = GetAvailableState(endpoint);
        return ZWaveEncapsulation.Encode(command, GetEncodingVersion(state, command.CommandClass), endpoint.Index, GetMultiChannelVersion(endpoint.Node));
    }

    /// <summary>
    /// The version a command of the command class is encoded in for the endpoint: the reported one or, while it is not
    /// known, the latest this library has definitions for (1 without any), as zwave-js does, since a node ignores the
    /// fields of later versions. For an endpoint that is not available it throws like the request itself, so that an
    /// argument check against a version no longer valid does not throw first.
    /// </summary>
    /// <exception cref="InvalidOperationException">The endpoint is not available, see <see cref="GetAvailableState"/>.</exception>
    public static byte GetEncodingVersion(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass) =>
        GetEncodingVersion(GetAvailableState(endpoint), commandClass);

    private static byte GetEncodingVersion(EndpointState state, ZWaveCommandClassId commandClass)
    {
        var version = GetReportedVersion(state, commandClass);
        return version > 0 ? version : Math.Max(ZWaveCommandClasses.GetLatestVersion(commandClass), (byte)1);
    }

    /// <summary>The version the interview decides by: the reported one, or 1 while it is not known.</summary>
    public static byte GetInterviewVersion(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass) =>
        GetInterviewVersion(endpoint.State, commandClass);

    /// <summary>The version the interview decides by for an endpoint state: the reported one, or 1 while it is not known.</summary>
    public static byte GetInterviewVersion(EndpointState state, ZWaveCommandClassId commandClass) =>
        Math.Max(GetReportedVersion(state, commandClass), (byte)1);

    /// <summary>
    /// Encodes a Supervision Report in the encapsulations its Supervision Get came through: Multi Instance or Multi Channel
    /// (in the node's Multi Channel version, at least 2 while it is not known) for an endpoint above 0, then CRC-16, the
    /// order in which zwave-js wraps.
    /// </summary>
    public static byte[] EncodeSupervisionAnswer(ZWaveNode node, ZWaveSupervisionAnswer answer)
    {
        var layers = answer.LayersOutsideSupervision;
        var multiChannelVersion = layers.HasFlag(ZWaveEncapsulationLayers.MultiInstance)
            ? MultiChannelMultiInstanceCmdEncap.MinimumVersion
            : Math.Max(GetMultiChannelVersion(node), MultiChannelCmdEncap.MinimumVersion);
        var bytes = ZWaveEncapsulation.Encode(answer.Report, SupervisionReport.MinimumVersion, answer.Endpoint, multiChannelVersion);
        return layers.HasFlag(ZWaveEncapsulationLayers.Crc16) ? WrapCrc16(bytes) : bytes;
    }

    private static byte GetReportedVersion(EndpointState state, ZWaveCommandClassId commandClass) =>
        state.CommandClasses.GetValueOrDefault(commandClass).Version;

    // Only a known version 1 selects Multi Instance, as in zwave-js. A request that found its endpoint just before a
    // reinterview discarded the root's command classes sees version 0 here.
    private static byte GetMultiChannelVersion(ZWaveNode node)
    {
        var version = GetReportedVersion(node.Endpoints[0].State, ZWaveCommandClassId.MultiChannel);
        return version > 0 ? version : MultiChannelCmdEncap.MinimumVersion;
    }

    /// <summary>
    /// Reads the endpoint's state, or throws for a Multi Channel endpoint that is not in its node's
    /// <see cref="ZWaveNode.Endpoints"/>. The caller uses only the returned state, as a reinterview may empty
    /// <see cref="ZWaveEndpoint.State"/> at any time. A root is always available.
    /// </summary>
    /// <exception cref="InvalidOperationException">A reinterview set the endpoint aside, or the node no longer has it.</exception>
    public static EndpointState GetAvailableState(ZWaveEndpoint endpoint)
    {
        // The dispatch loop gives an endpoint its state before it lists the endpoint, and removes the endpoint from the list
        // before it empties the state. Both fields are volatile, so a reader that reads the state first and then the list
        // finds an endpoint whose state was emptied no longer listed, unless the interview found it again between the two
        // reads. Therefore the emptied state is rejected on its own, and the list rejects an endpoint that was removed but
        // not emptied yet.
        var node = endpoint.Node;
        var state = endpoint.State;
        if (endpoint.Index > 0 && (ReferenceEquals(state, EndpointState.SetAside) || !node.Endpoints.Contains(endpoint)))
        {
            throw new InvalidOperationException(
                $"Endpoint {endpoint.Index} of node {node.Id} is not available: a reinterview set it aside until the interview finds it again, or the node no longer has it.");
        }

        return state;
    }

    private static byte[] WrapCrc16(byte[] command) => new Crc16Encap
    {
        EncapsulatedCommandClass = (ZWaveCommandClassId)command[0],
        EncapsulatedCommand = command[1],
        Data = command.AsMemory(2),
        Checksum = Crc16.Compute([(byte)ZWaveCommandClassId.Crc16Encap, Crc16Encap.CommandId, .. command])
    }.Encode(Crc16Encap.MinimumVersion);
}
