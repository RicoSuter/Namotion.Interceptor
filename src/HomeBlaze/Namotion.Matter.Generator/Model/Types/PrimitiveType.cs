namespace Namotion.Matter.Generator.Model.Types;

/// <summary>The C# representation of a primitive Matter data type.</summary>
public enum PrimitiveType
{
    /// <summary>No primitive; the reference is not <see cref="TypeKind.Primitive"/>.</summary>
    None,

    /// <summary><c>bool</c>.</summary>
    Boolean,

    /// <summary><c>byte</c>.</summary>
    UInt8,

    /// <summary><c>ushort</c>.</summary>
    UInt16,

    /// <summary><c>uint</c>.</summary>
    UInt32,

    /// <summary><c>ulong</c>.</summary>
    UInt64,

    /// <summary><c>sbyte</c>.</summary>
    Int8,

    /// <summary><c>short</c>.</summary>
    Int16,

    /// <summary><c>int</c>.</summary>
    Int32,

    /// <summary><c>long</c>.</summary>
    Int64,

    /// <summary><c>float</c>.</summary>
    Single,

    /// <summary><c>double</c>.</summary>
    Double,

    /// <summary><c>string</c>.</summary>
    String,

    /// <summary><c>byte[]</c>, an octet string.</summary>
    Bytes,

    /// <summary><c>DateTimeOffset</c> from seconds since the Matter epoch (<c>epoch-s</c>), converted by the backend.</summary>
    EpochSeconds,

    /// <summary><c>DateTimeOffset</c> from microseconds since the Matter epoch (<c>epoch-us</c>), converted by the backend.</summary>
    EpochMicroseconds,

    /// <summary><c>DateTimeOffset</c> from milliseconds since the Unix epoch (<c>posix-ms</c>).</summary>
    PosixMilliseconds,

    /// <summary>
    /// <c>DateTime</c> of kind <c>Unspecified</c> from seconds since 2000-01-01T00:00:00 of the node's wall clock: an
    /// <c>epoch-s</c> field the specification defines as local time.
    /// </summary>
    LocalEpochSeconds,

    /// <summary>
    /// <c>DateTime</c> of kind <c>Unspecified</c> from microseconds since 2000-01-01T00:00:00 of the node's wall clock: an
    /// <c>epoch-us</c> field the specification defines as local time.
    /// </summary>
    LocalEpochMicroseconds,

    /// <summary><c>TimeSpan</c> from an unsigned 32-bit count of seconds: <c>elapsed-s</c>, or a <c>uint32</c> or <c>epoch-s</c> field overridden to it.</summary>
    ElapsedSeconds,

    /// <summary><c>TimeSpan</c> from an unsigned 16-bit count of seconds: a <c>uint16</c> field overridden to <c>elapsed-s16</c>.</summary>
    ElapsedSeconds16,

    /// <summary><c>TimeSpan</c> from an unsigned 8-bit count of seconds: a <c>uint8</c> field overridden to <c>elapsed-s8</c>.</summary>
    ElapsedSeconds8,

    /// <summary><c>TimeSpan</c> from a signed 16-bit count of seconds: an <c>int16</c> field overridden to <c>offset-s16</c>.</summary>
    OffsetSeconds16,

    /// <summary><c>TimeSpan</c> from a signed 32-bit count of seconds: an <c>int32</c> field overridden to <c>offset-s32</c>.</summary>
    OffsetSeconds32
}
