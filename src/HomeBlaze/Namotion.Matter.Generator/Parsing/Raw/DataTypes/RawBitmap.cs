using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator.Parsing.Raw.DataTypes;

internal sealed record RawBitmap(string Name, string? Base, IReadOnlyList<RawBitfield> Bitfields) : RawDataType(Name)
{
    /// <summary>Gets the C# underlying type, <c>ulong</c> for <c>map64</c> and <c>uint</c> otherwise, and the width of <see cref="Base"/> in bits.</summary>
    /// <exception cref="InvalidDataException">The bitmap has no base type or one that is not a bitmap type.</exception>
    public (PrimitiveType Underlying, int Width) GetUnderlying(string path) => Base switch
    {
        "map8" => (PrimitiveType.UInt32, 8),
        "map16" => (PrimitiveType.UInt32, 16),
        "map32" => (PrimitiveType.UInt32, 32),
        "map64" => (PrimitiveType.UInt64, 64),
        null => throw new InvalidDataException($"{path}: the bitmap has no base type."),
        var other => throw new InvalidDataException($"{path}: the bitmap base type '{other}' is not map8, map16, map32 or map64.")
    };
}
