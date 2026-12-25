using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Parsing.Raw;
using Namotion.Matter.Generator.Parsing.Raw.DataTypes;

namespace Namotion.Matter.Generator.Parsing.Resolution;

/// <summary>Compares raw definitions by the parts that change the generated code.</summary>
internal static class RawShapes
{
    /// <summary>Gets whether a derived cluster's type is a complete definition rather than a refinement of the base type.</summary>
    public static bool IsCompleteDefinition(RawDataType dataType) => dataType switch
    {
        RawEnum enumType => enumType.Items.Count > 0,
        RawBitmap bitmap => bitmap.Bitfields.Count > 0,
        RawStruct structType => structType.Fields.Count > 0 && structType.Fields.All(field => field.Type is not null),
        _ => false
    };

    /// <summary>Gets whether <paramref name="general"/> can stand for <paramref name="specific"/>: the same struct, or an enum or bitmap with at least its members.</summary>
    public static bool IsCoveredBy(RawDataType specific, RawDataType general) => (specific, general) switch
    {
        (RawEnum a, RawEnum b) => !Members(a).Except(Members(b)).Any(),
        (RawBitmap a, RawBitmap b) => !Members(a).Except(Members(b)).Any(),
        _ => HaveSameShape(specific, general)
    };

    public static bool HaveSameShape(RawDataType left, RawDataType right) => (left, right) switch
    {
        (RawEnum a, RawEnum b) => Members(a).SequenceEqual(Members(b)),
        (RawBitmap a, RawBitmap b) => a.Base == b.Base && Members(a).SequenceEqual(Members(b)),
        (RawStruct a, RawStruct b) => a.IsFabricScoped == b.IsFabricScoped && HaveSameShape(a.Fields, b.Fields),
        _ => false
    };

    public static bool HaveSameShape(IReadOnlyList<RawField> left, IReadOnlyList<RawField> right)
        => left.Select(Shape).SequenceEqual(right.Select(Shape));

    private static IEnumerable<(ulong, string)> Members(RawEnum enumType) => enumType.Items.Select(item => (item.Value, item.Name));

    private static IEnumerable<(ulong, string)> Members(RawBitmap bitmap) => bitmap.Bitfields.Select(bit => ((ulong)bit.FromBit << 32 | (uint)bit.ToBit, bit.Name));

    private static (uint, string, string?, string?, bool, bool) Shape(RawField field)
        => (field.Id, field.Name, field.Type, field.EntryType, field.IsNullable, field.Conformance.IsAlwaysMandatory);
}
