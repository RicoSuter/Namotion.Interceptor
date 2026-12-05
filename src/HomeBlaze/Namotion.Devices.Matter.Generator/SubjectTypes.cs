using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;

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
        [PrimitiveType.String] = "string"
    };

    /// <summary>
    /// Gets the parameter type of a command field, which the operation dialog of HomeBlaze can enter, or null when the
    /// field needs the payload class. Integers up to 16 bits widen to <c>int</c> and <c>uint32</c> to <c>long</c>;
    /// <see cref="GetParameterConversion"/> converts them back.
    /// </summary>
    public static string? GetParameterTypeName(TypeReference type, Func<string, string> qualifyOwner) => type.Kind switch
    {
        TypeKind.Enum or TypeKind.Bitmap => MatterTypes.GetTypeName(type, "", qualifyOwner),
        TypeKind.Primitive => ParameterTypes.GetValueOrDefault(type.Primitive),
        _ => null
    };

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
