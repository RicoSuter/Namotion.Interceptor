using System.Globalization;
using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator;

/// <summary>Maps the data types of the specification to C# types and to the code that reads and writes them.</summary>
public static class MatterTypes
{
    private static readonly Dictionary<string, PrimitiveType> Primitives = new(StringComparer.Ordinal)
    {
        ["bool"] = PrimitiveType.Boolean,
        ["uint8"] = PrimitiveType.UInt8,
        ["uint16"] = PrimitiveType.UInt16,
        ["uint24"] = PrimitiveType.UInt32,
        ["uint32"] = PrimitiveType.UInt32,
        ["uint40"] = PrimitiveType.UInt64,
        ["uint48"] = PrimitiveType.UInt64,
        ["uint56"] = PrimitiveType.UInt64,
        ["uint64"] = PrimitiveType.UInt64,
        ["int8"] = PrimitiveType.Int8,
        ["int16"] = PrimitiveType.Int16,
        ["int24"] = PrimitiveType.Int32,
        ["int32"] = PrimitiveType.Int32,
        ["int40"] = PrimitiveType.Int64,
        ["int48"] = PrimitiveType.Int64,
        ["int56"] = PrimitiveType.Int64,
        ["int64"] = PrimitiveType.Int64,
        ["single"] = PrimitiveType.Single,
        ["double"] = PrimitiveType.Double,
        ["string"] = PrimitiveType.String,
        ["octstr"] = PrimitiveType.Bytes,
        ["enum8"] = PrimitiveType.UInt8,
        ["enum16"] = PrimitiveType.UInt16,
        ["map8"] = PrimitiveType.UInt8,
        ["map16"] = PrimitiveType.UInt16,
        ["map32"] = PrimitiveType.UInt32,
        ["map64"] = PrimitiveType.UInt64,
        ["percent"] = PrimitiveType.UInt8,
        ["percent100ths"] = PrimitiveType.UInt16,
        ["temperature"] = PrimitiveType.Int16,
        ["amperage-mA"] = PrimitiveType.Int64,
        ["voltage-mV"] = PrimitiveType.Int64,
        ["power-mW"] = PrimitiveType.Int64,
        ["power-mVA"] = PrimitiveType.Int64,
        ["power-mVAR"] = PrimitiveType.Int64,
        ["energy-mWh"] = PrimitiveType.Int64,
        ["energy-mVAh"] = PrimitiveType.Int64,
        ["energy-mVARh"] = PrimitiveType.Int64,
        ["money"] = PrimitiveType.Int64,
        ["epoch-s"] = PrimitiveType.EpochSeconds,
        ["epoch-us"] = PrimitiveType.EpochMicroseconds,
        ["posix-ms"] = PrimitiveType.PosixMilliseconds,
        ["systime-ms"] = PrimitiveType.UInt64,
        ["systime-us"] = PrimitiveType.UInt64,
        ["elapsed-s"] = PrimitiveType.ElapsedSeconds,
        // Not Matter types: the replacements of a type override for a count of seconds that keeps its integer type.
        ["elapsed-s16"] = PrimitiveType.ElapsedSeconds16,
        ["elapsed-s8"] = PrimitiveType.ElapsedSeconds8,
        ["offset-s16"] = PrimitiveType.OffsetSeconds16,
        ["offset-s32"] = PrimitiveType.OffsetSeconds32,
        ["status"] = PrimitiveType.UInt8,
        ["priority"] = PrimitiveType.UInt8,
        ["fabric-idx"] = PrimitiveType.UInt8,
        ["fabric-id"] = PrimitiveType.UInt64,
        ["node-id"] = PrimitiveType.UInt64,
        ["subject-id"] = PrimitiveType.UInt64,
        ["vendor-id"] = PrimitiveType.UInt16,
        ["group-id"] = PrimitiveType.UInt16,
        ["endpoint-no"] = PrimitiveType.UInt16,
        ["devtype-id"] = PrimitiveType.UInt32,
        ["cluster-id"] = PrimitiveType.UInt32,
        ["attrib-id"] = PrimitiveType.UInt32,
        ["field-id"] = PrimitiveType.UInt32,
        ["event-id"] = PrimitiveType.UInt32,
        ["command-id"] = PrimitiveType.UInt32,
        ["data-ver"] = PrimitiveType.UInt32,
        ["trans-id"] = PrimitiveType.UInt32,
        ["event-no"] = PrimitiveType.UInt64,
        ["entry-idx"] = PrimitiveType.UInt16,
        ["namespace"] = PrimitiveType.UInt8,
        ["tag"] = PrimitiveType.UInt8,
        ["hwadr"] = PrimitiveType.Bytes,
        ["ipadr"] = PrimitiveType.Bytes,
        ["ipv4adr"] = PrimitiveType.Bytes,
        ["ipv6adr"] = PrimitiveType.Bytes,
        ["ipv6pre"] = PrimitiveType.Bytes
    };

    // The C# type, the expression that reads a MatterValue {0} and the statement that writes a value {0}.
    private static readonly Dictionary<PrimitiveType, (string TypeName, string Read, string Write)> Mappings = new()
    {
        [PrimitiveType.Boolean] = ("bool", "{0}.GetBoolean()", "writer.WriteBoolean({0});"),
        [PrimitiveType.UInt8] = ("byte", "{0}.GetByte()", "writer.WriteUInt64({0});"),
        [PrimitiveType.UInt16] = ("ushort", "{0}.GetUInt16()", "writer.WriteUInt64({0});"),
        [PrimitiveType.UInt32] = ("uint", "{0}.GetUInt32()", "writer.WriteUInt64({0});"),
        [PrimitiveType.UInt64] = ("ulong", "{0}.GetUInt64()", "writer.WriteUInt64({0});"),
        [PrimitiveType.Int8] = ("sbyte", "{0}.GetSByte()", "writer.WriteInt64({0});"),
        [PrimitiveType.Int16] = ("short", "{0}.GetInt16()", "writer.WriteInt64({0});"),
        [PrimitiveType.Int32] = ("int", "{0}.GetInt32()", "writer.WriteInt64({0});"),
        [PrimitiveType.Int64] = ("long", "{0}.GetInt64()", "writer.WriteInt64({0});"),
        [PrimitiveType.Single] = ("float", "{0}.GetSingle()", "writer.WriteDouble({0});"),
        [PrimitiveType.Double] = ("double", "{0}.GetDouble()", "writer.WriteDouble({0});"),
        [PrimitiveType.String] = ("string", "{0}.GetString()", "writer.WriteString({0});"),
        [PrimitiveType.Bytes] = ("byte[]", "{0}.GetBytes()", "writer.WriteBytes({0});"),
        [PrimitiveType.EpochSeconds] = ("DateTimeOffset", "{0}.GetEpochSeconds()", "writer.WriteInt64(MatterTime.ToEpochSeconds({0}));"),
        [PrimitiveType.EpochMicroseconds] = ("DateTimeOffset", "{0}.GetEpochMicroseconds()", "writer.WriteInt64(MatterTime.ToEpochMicroseconds({0}));"),
        [PrimitiveType.PosixMilliseconds] = ("DateTimeOffset", "{0}.GetPosixMilliseconds()", "writer.WriteInt64(MatterTime.ToPosixMilliseconds({0}));"),
        [PrimitiveType.LocalEpochSeconds] = ("DateTime", "{0}.GetLocalEpochSeconds()", "writer.WriteInt64(MatterTime.ToLocalEpochSeconds({0}));"),
        [PrimitiveType.LocalEpochMicroseconds] = ("DateTime", "{0}.GetLocalEpochMicroseconds()", "writer.WriteInt64(MatterTime.ToLocalEpochMicroseconds({0}));"),
        [PrimitiveType.ElapsedSeconds] = ("TimeSpan", "{0}.GetElapsedSeconds()", "writer.WriteInt64(MatterTime.ToSeconds({0}, 0, uint.MaxValue));"),
        [PrimitiveType.ElapsedSeconds16] = ("TimeSpan", "TimeSpan.FromSeconds({0}.GetUInt16())", "writer.WriteInt64(MatterTime.ToSeconds({0}, 0, ushort.MaxValue));"),
        [PrimitiveType.ElapsedSeconds8] = ("TimeSpan", "TimeSpan.FromSeconds({0}.GetByte())", "writer.WriteInt64(MatterTime.ToSeconds({0}, 0, byte.MaxValue));"),
        [PrimitiveType.OffsetSeconds16] = ("TimeSpan", "TimeSpan.FromSeconds({0}.GetInt16())", "writer.WriteInt64(MatterTime.ToSeconds({0}, short.MinValue, short.MaxValue));"),
        [PrimitiveType.OffsetSeconds32] = ("TimeSpan", "TimeSpan.FromSeconds({0}.GetInt32())", "writer.WriteInt64(MatterTime.ToSeconds({0}, int.MinValue, int.MaxValue));")
    };

    /// <summary>Gets the primitive of a base data type name, or <see cref="PrimitiveType.None"/> for any other name.</summary>
    public static PrimitiveType GetPrimitive(string typeName) => Primitives.GetValueOrDefault(typeName);

    /// <summary>
    /// Gets the C# type of a reference, qualified with its owner when it is declared outside <paramref name="currentClass"/>.
    /// <paramref name="qualifyOwner"/>, when given, names the owner of every declared type instead, also of the current class.
    /// </summary>
    public static string GetTypeName(TypeReference type, string currentClass, Func<string, string>? qualifyOwner = null) => type.Kind switch
    {
        TypeKind.Primitive => Mappings[type.Primitive].TypeName,
        TypeKind.List => $"IReadOnlyList<{GetTypeName(type.EntryType!, currentClass, qualifyOwner)}>",
        _ when qualifyOwner is not null => $"{qualifyOwner(type.Owner!)}.{type.Name}",
        _ => type.Owner == currentClass ? type.Name : $"{type.Owner}.{type.Name}"
    };

    /// <summary>
    /// Gets the C# type of a field: <c>Optional&lt;T?&gt;</c> when it is both optional and nullable, so that absent and
    /// null differ, <c>T?</c> when it is optional or nullable, and <c>T</c> otherwise.
    /// </summary>
    public static string GetFieldTypeName(FieldDefinition field, string currentClass)
    {
        var typeName = GetTypeName(field.Type, currentClass);
        return field switch
        {
            { IsOptional: true, IsNullable: true } => $"Optional<{typeName}?>",
            { IsOptional: true } or { IsNullable: true } => typeName + "?",
            _ => typeName
        };
    }

    /// <summary>
    /// Gets an expression that reads a non-null value of <paramref name="type"/> from the <c>MatterValue</c> expression
    /// <paramref name="value"/>, with type names as <see cref="GetTypeName"/> writes them.
    /// </summary>
    public static string GetReadExpression(TypeReference type, string value, string currentClass, Func<string, string>? qualifyOwner = null) => type.Kind switch
    {
        TypeKind.Primitive => string.Format(CultureInfo.InvariantCulture, Mappings[type.Primitive].Read, value),
        TypeKind.Enum => $"({GetTypeName(type, currentClass, qualifyOwner)}){value}.GetInt32()",
        TypeKind.Bitmap => type.Primitive == PrimitiveType.UInt64
            ? $"({GetTypeName(type, currentClass, qualifyOwner)}){value}.GetUInt64()"
            : $"({GetTypeName(type, currentClass, qualifyOwner)}){value}.GetUInt32()",
        TypeKind.Struct => $"{GetTypeName(type, currentClass, qualifyOwner)}.Read({value})",
        _ when type.EntryType!.Kind == TypeKind.Struct => $"{value}.GetList({GetTypeName(type.EntryType, currentClass, qualifyOwner)}.Read)",
        _ => $"{value}.GetList(static item => {GetReadExpression(type.EntryType, "item", currentClass, qualifyOwner)})"
    };

    /// <summary>Gets the statements that write the non-null value expression <paramref name="value"/> to <c>writer</c>.</summary>
    public static IReadOnlyList<string> GetWriteStatements(TypeReference type, string value, string currentClass)
    {
        switch (type.Kind)
        {
            case TypeKind.Primitive:
                return [string.Format(CultureInfo.InvariantCulture, Mappings[type.Primitive].Write, value)];

            case TypeKind.Enum:
            case TypeKind.Bitmap:
                return [$"writer.WriteUInt64((ulong){value});"];

            case TypeKind.Struct:
                return [$"{value}.Write(writer);"];

            default:
                var entryType = type.EntryType!;
                if (entryType.Kind == TypeKind.Struct)
                {
                    return [$"MatterFields.WriteList(writer, {value});"];
                }

                // A list entry is never a list, so the loop variable cannot be shadowed.
                var entryStatements = GetWriteStatements(entryType, $"{value}[index]", currentClass).Select(statement => "    " + statement);
                return ["writer.WriteStartList();", $"for (var index = 0; index < {value}.Count; index++)", "{", .. entryStatements, "}", "writer.WriteEndList();"];
        }
    }
}
