using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;
using Namotion.Matter.Generator.Parsing.RawDataTypes;
using Namotion.Matter.Generator.Parsing.Resolution;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>Creates the enums, bitmaps and structs a class declares.</summary>
internal sealed class DataTypeFactory(DefinitionFactory fields, NameResolver names)
{
    private const uint FabricIndexFieldId = 254;

    public DataTypeDefinition Create(ClassPlan plan, RawDataType dataType)
    {
        var path = $"{plan.Name}.{dataType.Name}";
        var name = names.GetIdentifier(path, dataType.Name);
        return dataType switch
        {
            RawEnum enumType => new EnumDefinition(name, dataType.Name, enumType.Items
                .Where(item => DefinitionFactory.IsPresent(item.Conformance))
                .Select(item => new EnumItemDefinition(item.Value, names.GetIdentifier($"{path}.{item.Name}", item.Name), item.Name))
                .ToArray()),
            RawBitmap bitmap => CreateBitmap(path, name, bitmap),
            RawStruct structType => CreateStruct(plan, path, name, structType),
            _ => throw new InvalidDataException($"{path}: unsupported data type {dataType.GetType().Name}.")
        };
    }

    private BitmapDefinition CreateBitmap(string path, string name, RawBitmap bitmap)
    {
        var bitfields = bitmap.Bitfields
            .Where(bitfield => DefinitionFactory.IsPresent(bitfield.Conformance))
            .Select(bitfield => new BitfieldDefinition(bitfield.FromBit, bitfield.ToBit, names.GetIdentifier($"{path}.{bitfield.Name}", bitfield.Name), bitfield.Name))
            .ToArray();
        var (underlying, width) = bitmap.Base switch
        {
            "map8" => (PrimitiveType.UInt32, 8),
            "map16" => (PrimitiveType.UInt32, 16),
            "map32" => (PrimitiveType.UInt32, 32),
            "map64" => (PrimitiveType.UInt64, 64),
            var other => throw new InvalidDataException($"{path}: the bitmap base type '{other}' is not map8, map16, map32 or map64.")
        };

        var outside = bitfields.FirstOrDefault(bitfield => bitfield.FromBit < 0 || bitfield.FromBit > bitfield.ToBit || bitfield.ToBit >= width);
        if (outside is not null)
        {
            throw new InvalidDataException($"{path}.{outside.SpecificationName}: the bits {outside.FromBit} to {outside.ToBit} do not fit the {width} bits of {bitmap.Base}.");
        }

        return new BitmapDefinition(name, bitmap.Name, underlying, bitfields);
    }

    private StructDefinition CreateStruct(ClassPlan plan, string path, string name, RawStruct structType)
    {
        // The node fills the FabricIndex field of a fabric-scoped struct from the accessing fabric, so a client leaves it
        // out when writing although matter.js inherits a mandatory conformance for it.
        var structFields = fields.CreateFields(plan, structType.Fields, path)
            .Select(field => structType.IsFabricScoped && field.Id == FabricIndexFieldId ? field with { IsOptional = true } : field)
            .ToArray();
        return new StructDefinition(name, structType.Name, StructKind.Struct, structFields);
    }
}
