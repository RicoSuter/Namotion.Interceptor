using System.Buffers;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A command that was not decoded, with its raw payload.
/// </summary>
/// <param name="CommandClass">The command class ID, or 0 when the frame was empty.</param>
/// <param name="Command">The command ID, or 0 when the frame had no command ID.</param>
/// <param name="Payload">The bytes after the command ID.</param>
/// <param name="Reason">Why the command was not decoded.</param>
public sealed record UnknownCommand(ZWaveCommandClassId CommandClass, byte Command, ReadOnlyMemory<byte> Payload, UnknownCommandReason Reason) : IZWaveCommand
{
    /// <summary>
    /// Writes the payload unchanged, whatever the version, so the command encodes back to the frame it was decoded from,
    /// except a frame shorter than two bytes, which encodes as its command class (0 for an empty frame) and the command 0.
    /// </summary>
    public void EncodePayload(IBufferWriter<byte> buffer, byte version) => ZWaveEncoding.WriteBytes(buffer, Payload.Span);

    /// <summary>
    /// Gets whether the other command has the same command class, command, reason and payload bytes.
    /// </summary>
    public bool Equals(UnknownCommand? other)
        => other is not null
           && CommandClass == other.CommandClass
           && Command == other.Command
           && Reason == other.Reason
           && ZWaveEquality.BytesEqual(Payload, other.Payload);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(CommandClass);
        hash.Add(Command);
        hash.Add(Reason);
        ZWaveEquality.AddBytes(ref hash, Payload);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Creates an unknown command from a whole command (command class ID, command ID, payload); a frame shorter than
    /// two bytes is always <see cref="UnknownCommandReason.Malformed"/>.
    /// </summary>
    public static UnknownCommand Create(ReadOnlySpan<byte> command, UnknownCommandReason reason) => command.Length switch
    {
        0 => new UnknownCommand(0, 0, ReadOnlyMemory<byte>.Empty, UnknownCommandReason.Malformed),
        1 => new UnknownCommand((ZWaveCommandClassId)command[0], 0, ReadOnlyMemory<byte>.Empty, UnknownCommandReason.Malformed),
        _ => new UnknownCommand((ZWaveCommandClassId)command[0], command[1], command[2..].ToArray(), reason)
    };
}
