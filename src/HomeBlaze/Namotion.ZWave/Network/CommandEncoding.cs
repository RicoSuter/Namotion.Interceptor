using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

internal static class CommandEncoding
{
    /// <summary>ACK, auto route and explore, as zwave-js sends commands.</summary>
    public const byte DefaultTransmitOptions = 0x25;

    /// <summary>ACK only: a ping should not make the controller search routes for seconds.</summary>
    public const byte PingTransmitOptions = 0x01;

    /// <summary>
    /// Encodes a command for an endpoint in the version the endpoint reported for its command class (1 while it is not
    /// known), wrapped for the endpoint in the node's Multi Channel version.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The command needs a later version than the endpoint supports, a value does not fit, or the node's Multi Channel version is not known for an endpoint above 0.</exception>
    /// <exception cref="InvalidOperationException">The command's parameters are inconsistent, see <see cref="IZWaveCommand.EncodePayload"/>.</exception>
    public static byte[] Encode(ZWaveEndpoint endpoint, IZWaveCommand command) =>
        ZWaveEncapsulation.Encode(command, GetVersion(endpoint, command.CommandClass), endpoint.Index, GetMultiChannelVersion(endpoint.Node));

    /// <summary>The version a command of the command class is encoded in for the endpoint: the reported one, or 1 while it is not known.</summary>
    public static byte GetVersion(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass) =>
        endpoint.State.CommandClasses.TryGetValue(commandClass, out var state) && state.Version > 0 ? state.Version : (byte)1;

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

    private static byte GetMultiChannelVersion(ZWaveNode node) =>
        node.Endpoints[0].State.CommandClasses.GetValueOrDefault(ZWaveCommandClassId.MultiChannel).Version;

    private static byte[] WrapCrc16(byte[] command) => new Crc16Encap
    {
        EncapsulatedCommandClass = (ZWaveCommandClassId)command[0],
        EncapsulatedCommand = command[1],
        Data = command.AsMemory(2),
        Checksum = Crc16.Compute([(byte)ZWaveCommandClassId.Crc16Encap, Crc16Encap.CommandId, .. command])
    }.Encode(Crc16Encap.MinimumVersion);
}
