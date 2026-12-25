namespace Namotion.Matter.Generator.Model.Types;

/// <summary>
/// A resolved data type: a primitive, a list, or an enum, bitmap or struct declared in the generated class
/// <see cref="Owner"/>.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Name">The C# name of the declared type, or the specification name of a primitive.</param>
/// <param name="Owner">The generated class that declares the type, or null for a primitive or list.</param>
/// <param name="Primitive">The primitive type, the underlying type of a bitmap (<see cref="PrimitiveType.UInt32"/> or <see cref="PrimitiveType.UInt64"/>), or <see cref="PrimitiveType.None"/>.</param>
/// <param name="EntryType">The entry type of a list, or null.</param>
public sealed record TypeReference(TypeKind Kind, string Name, string? Owner, PrimitiveType Primitive, TypeReference? EntryType)
{
    /// <summary>Creates a primitive reference.</summary>
    public static TypeReference ForPrimitive(string specificationName, PrimitiveType primitive)
        => new(TypeKind.Primitive, specificationName, null, primitive, null);

    /// <summary>Creates a reference to an enum, bitmap or struct declared in the generated class <paramref name="owner"/>.</summary>
    public static TypeReference ForDeclared(TypeKind kind, string name, string owner) => new(kind, name, owner, PrimitiveType.None, null);

    /// <summary>Creates a reference to a bitmap declared in the generated class <paramref name="owner"/>.</summary>
    public static TypeReference ForBitmap(string name, string owner, PrimitiveType underlying) => new(TypeKind.Bitmap, name, owner, underlying, null);

    /// <summary>Creates a list reference.</summary>
    public static TypeReference ForList(TypeReference entryType) => new(TypeKind.List, "list", null, PrimitiveType.None, entryType);
}
