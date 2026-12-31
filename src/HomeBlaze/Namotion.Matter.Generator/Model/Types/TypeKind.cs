namespace Namotion.Matter.Generator.Model.Types;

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
