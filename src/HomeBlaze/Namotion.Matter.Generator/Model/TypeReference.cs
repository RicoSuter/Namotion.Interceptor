namespace Namotion.Matter.Generator.Model;

/// <summary>The kind of a <see cref="TypeReference"/>.</summary>
public enum TypeKind
{
    /// <summary>A primitive value, see <see cref="TypeReference.Primitive"/>.</summary>
    Primitive,

    /// <summary>An enum declared in a generated class.</summary>
    Enum,

    /// <summary>A bitmap declared in a generated class.</summary>
    Bitmap,

    /// <summary>A struct declared in a generated class.</summary>
    Struct,

    /// <summary>A list, see <see cref="TypeReference.EntryType"/>.</summary>
    List
}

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
    LocalEpochMicroseconds
}

/// <summary>
/// A resolved data type: a primitive, a list, or an enum, bitmap or struct declared in the generated class
/// <see cref="Owner"/>.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Name">The C# name of the declared type, or the specification name of a primitive.</param>
/// <param name="Owner">The generated class that declares the type, or null for a primitive or list.</param>
/// <param name="Primitive">The primitive type, or <see cref="PrimitiveType.None"/>.</param>
/// <param name="EntryType">The entry type of a list, or null.</param>
public sealed record TypeReference(TypeKind Kind, string Name, string? Owner, PrimitiveType Primitive, TypeReference? EntryType)
{
    /// <summary>Creates a primitive reference.</summary>
    public static TypeReference ForPrimitive(string specificationName, PrimitiveType primitive)
        => new(TypeKind.Primitive, specificationName, null, primitive, null);

    /// <summary>Creates a reference to an enum, bitmap or struct declared in the generated class <paramref name="owner"/>.</summary>
    public static TypeReference ForDeclared(TypeKind kind, string name, string owner) => new(kind, name, owner, PrimitiveType.None, null);

    /// <summary>Creates a list reference.</summary>
    public static TypeReference ForList(TypeReference entryType) => new(TypeKind.List, "list", null, PrimitiveType.None, entryType);
}
