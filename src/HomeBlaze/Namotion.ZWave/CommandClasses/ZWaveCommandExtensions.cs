using System.Buffers;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Encoding of whole commands.
/// </summary>
public static class ZWaveCommandExtensions
{
    /// <summary>
    /// Encodes the command class ID, the command ID and the payload in the layout of <paramref name="version"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">See <see cref="IZWaveCommand.EncodePayload"/>.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="IZWaveCommand.EncodePayload"/>.</exception>
    public static byte[] Encode(this IZWaveCommand command, byte version)
    {
        ArgumentNullException.ThrowIfNull(command);
        var buffer = new ArrayBufferWriter<byte>(16);
        ZWaveEncoding.WriteByte(buffer, (byte)command.CommandClass);
        ZWaveEncoding.WriteByte(buffer, command.Command);
        command.EncodePayload(buffer, version);
        return buffer.WrittenSpan.ToArray();
    }
}
