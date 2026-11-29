using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;

namespace Namotion.Devices.Matter.Generator;

/// <summary>
/// Maps Matter types to the C# types and read expressions of the cluster subjects. Declared types are qualified with
/// <c>global::</c>, because a subject property can carry the name of its cluster class (<c>OnOffCluster.OnOff</c>), which
/// would hide the class <c>Namotion.Matter.Clusters.OnOff</c> in an expression.
/// </summary>
public static class SubjectTypes
{
    private const string ClustersNamespace = "global::Namotion.Matter.Clusters.";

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

    /// <summary>Gets the C# type of a reference.</summary>
    public static string GetTypeName(TypeReference type) => type.Kind switch
    {
        TypeKind.Primitive => MatterTypes.GetTypeName(type, ""),
        TypeKind.List => $"IReadOnlyList<{GetTypeName(type.EntryType!)}>",
        _ => ClustersNamespace + type.Owner + "." + type.Name
    };

    /// <summary>Gets an expression that reads a non-null value of the type from the <c>MatterValue</c> named <paramref name="value"/>.</summary>
    public static string GetReadExpression(TypeReference type, string value) => type.Kind switch
    {
        TypeKind.Primitive => MatterTypes.GetReadExpression(type, value, ""),
        TypeKind.Enum => $"({GetTypeName(type)}){value}.GetInt32()",
        TypeKind.Bitmap => $"({GetTypeName(type)}){value}.GetUInt64()",
        TypeKind.Struct => $"{GetTypeName(type)}.Read({value})",
        _ when type.EntryType!.Kind == TypeKind.Struct => $"{value}.GetList({GetTypeName(type.EntryType)}.Read)",
        _ => $"{value}.GetList(static item => {GetReadExpression(type.EntryType, "item")})"
    };

    /// <summary>
    /// Gets the parameter type of a command field in a method that takes the fields one by one, which the operation dialog
    /// of HomeBlaze can enter, or null when the field needs the payload class. Small integers widen to <c>int</c> or
    /// <c>long</c>, which the generated method converts back with a range check.
    /// </summary>
    public static string? GetParameterTypeName(TypeReference type) => type.Kind switch
    {
        TypeKind.Enum or TypeKind.Bitmap => GetTypeName(type),
        TypeKind.Primitive => ParameterTypes.GetValueOrDefault(type.Primitive),
        _ => null
    };

    /// <summary>Gets the expression that converts a parameter of <see cref="GetParameterTypeName"/> back to the field type.</summary>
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
