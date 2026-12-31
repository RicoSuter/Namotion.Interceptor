using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Devices.Matter.Generator;

/// <summary>Maps the fields of commands to the parameters of the generated methods that take the fields one by one.</summary>
public static class SubjectTypes
{
    private static readonly Dictionary<PrimitiveType, string> ParameterTypes = new()
    {
        [PrimitiveType.Boolean] = "bool",
        [PrimitiveType.UInt8] = "int",
        [PrimitiveType.Int8] = "int",
        [PrimitiveType.UInt16] = "int",
        [PrimitiveType.Int16] = "int",
        [PrimitiveType.Int32] = "int",
        [PrimitiveType.UInt32] = "long",
        [PrimitiveType.Int64] = "long",
        [PrimitiveType.Single] = "float",
        [PrimitiveType.Double] = "double",
        [PrimitiveType.String] = "string",
        [PrimitiveType.EpochSeconds] = "DateTimeOffset",
        [PrimitiveType.EpochMicroseconds] = "DateTimeOffset",
        [PrimitiveType.PosixMilliseconds] = "DateTimeOffset",
        [PrimitiveType.LocalEpochSeconds] = "DateTime",
        [PrimitiveType.LocalEpochMicroseconds] = "DateTime",
        [PrimitiveType.ElapsedSeconds] = "TimeSpan",
        [PrimitiveType.ElapsedSeconds16] = "TimeSpan",
        [PrimitiveType.ElapsedSeconds8] = "TimeSpan",
        [PrimitiveType.OffsetSeconds16] = "TimeSpan",
        [PrimitiveType.OffsetSeconds32] = "TimeSpan"
    };

    /// <summary>
    /// Gets the parameter type of a command field, which the operation dialog of HomeBlaze can enter, or null when the
    /// field needs the payload class. Integers up to 16 bits widen to <c>int</c> and <c>uint32</c> to <c>long</c>;
    /// <see cref="GetParameterConversion"/> converts them back. Times and durations keep their field type, whose
    /// writing checks the range of the wire type.
    /// </summary>
    public static string? GetParameterTypeName(TypeReference type, Func<string, string> qualifyOwner) => type.Kind switch
    {
        TypeKind.Enum or TypeKind.Bitmap => MatterTypes.GetTypeName(type, "", qualifyOwner),
        TypeKind.Primitive => ParameterTypes.GetValueOrDefault(type.Primitive),
        _ => null
    };

    /// <summary>Gets whether a command gets a method that takes its fields one by one: every mandatory field has a type the operation dialog can enter.</summary>
    public static bool HasFieldByFieldForm(CommandDefinition command)
        // An optional field of another type, such as the PIN code of a door lock command, is sent absent by that
        // method; the method that takes the payload class sets it.
        => command.Fields.All(field => field.IsOptional || IsSimple(field));

    /// <summary>Gets whether a field has a parameter type, see <see cref="GetParameterTypeName"/>.</summary>
    public static bool IsSimple(FieldDefinition field) => GetParameterTypeName(field.Type, static owner => owner) is not null;

    /// <summary>
    /// Gets the expression that converts the time or duration <paramref name="value"/> to its wire count as the payload
    /// writes it, throwing for a value the wire type cannot hold with <paramref name="parameter"/> as the parameter name,
    /// or null for a field of another type.
    /// </summary>
    /// <exception cref="InvalidOperationException">The payload writes the type without a <c>MatterTime</c> conversion.</exception>
    public static string? GetWireConversion(TypeReference type, string value, string parameter)
    {
        if (type.Kind != TypeKind.Primitive || ParameterTypes.GetValueOrDefault(type.Primitive) is not ("DateTimeOffset" or "DateTime" or "TimeSpan"))
        {
            return null;
        }

        // The conversion of the canonical write statement, writer.WriteInt64(MatterTime.ToX(value, ...));, with the parameter name added.
        const string prefix = "writer.WriteInt64(";
        const string suffix = "));";
        var statement = MatterTypes.GetWriteStatements(type, value, "").Single();
        return statement.StartsWith(prefix + "MatterTime.", StringComparison.Ordinal) && statement.EndsWith(suffix, StringComparison.Ordinal)
            ? $"{statement[prefix.Length..^suffix.Length]}, nameof({parameter}))"
            : throw new InvalidOperationException($"The write statement '{statement}' is no MatterTime conversion.");
    }

    /// <summary>Gets the expression that converts a parameter of <see cref="GetParameterTypeName"/> back to the field type, with a range check.</summary>
    public static string GetParameterConversion(TypeReference type, string parameter) => type.Kind == TypeKind.Primitive
        ? type.Primitive switch
        {
            PrimitiveType.UInt8 => $"ToUInt8({parameter}, nameof({parameter}))",
            PrimitiveType.Int8 => $"ToInt8({parameter}, nameof({parameter}))",
            PrimitiveType.UInt16 => $"ToUInt16({parameter}, nameof({parameter}))",
            PrimitiveType.Int16 => $"ToInt16({parameter}, nameof({parameter}))",
            PrimitiveType.UInt32 => $"ToUInt32({parameter}, nameof({parameter}))",
            _ => parameter
        }
        : parameter;
}
