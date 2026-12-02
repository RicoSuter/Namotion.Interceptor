using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A command of a Z-Wave command class. Its payload is the bytes after the command class ID and the command ID.
/// </summary>
public interface IZWaveCommand
{
    /// <summary>Gets the command class of the command.</summary>
    ZWaveCommandClassId CommandClass { get; }

    /// <summary>Gets the ID of the command within its command class.</summary>
    byte Command { get; }

    /// <summary>
    /// Writes the payload in the layout of the command class version <paramref name="version"/>. Parameters that version
    /// lacks are not written, and writing stops at the first optional parameter without a value, including a conditional
    /// parameter whose condition holds, so every command that <c>TryDecode</c> returns can be encoded in the latest version.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="version"/> is below the version that introduced the command, or a value does not fit its field.</exception>
    /// <exception cref="InvalidOperationException">A parameter is set while an earlier optional or conditional parameter is not, only some fields of an optional byte of fields are set, a conditional parameter is set although its condition excludes it, or parameters that share a size field have different lengths.</exception>
    void EncodePayload(IBufferWriter<byte> buffer, byte version);
}

/// <summary>
/// A command with a definition: decodable from its payload.
/// </summary>
/// <typeparam name="TSelf">The command type.</typeparam>
public interface IZWaveCommand<TSelf> : IZWaveCommand
    where TSelf : class, IZWaveCommand<TSelf>
{
    /// <summary>Gets the command class of the command.</summary>
    static abstract ZWaveCommandClassId CommandClassId { get; }

    /// <summary>Gets the ID of the command within its command class.</summary>
    static abstract byte CommandId { get; }

    /// <summary>Gets the command class version that introduced the command.</summary>
    static abstract byte MinimumVersion { get; }

    /// <summary>
    /// Decodes a payload. A payload shorter than the layout of the newest version is accepted: the parameters it lacks
    /// are null. Returns false when a parameter of the command's first version is missing or a size does not fit.
    /// </summary>
    /// <remarks>
    /// An optional parameter whose size field promises more bytes than the payload has is null, like a missing one. Encoding
    /// such a command writes 0 to the size field, so decoding those bytes gives an empty parameter instead of null.
    /// </remarks>
    static abstract bool TryDecode(ReadOnlySpan<byte> payload, [NotNullWhen(true)] out TSelf? command);
}
