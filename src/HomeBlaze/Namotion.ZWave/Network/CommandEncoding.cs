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
    public static byte[] Encode(ZWaveEndpoint endpoint, IZWaveCommand command)
    {
        var version = endpoint.State.CommandClasses.TryGetValue(command.CommandClass, out var state) && state.Version > 0 ? state.Version : (byte)1;
        var multiChannelVersion = endpoint.Node.Endpoints[0].State.CommandClasses.GetValueOrDefault(ZWaveCommandClassId.MultiChannel).Version;
        return ZWaveEncapsulation.Encode(command, version, endpoint.Index, multiChannelVersion);
    }
}
