using Namotion.ZWave.Generator.Model;
using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// C# expressions shared by the decode and encode writers.
/// </summary>
internal static class Expressions
{
    public static string Local(int parameterKey) => "p" + CSharpText.Integer(parameterKey);

    /// <summary>The value of a decoded parameter's local: unwrapped when the parameter is optional.</summary>
    public static string LocalValue(ScopePlan scope, int parameterKey)
        => scope.IsOptional(scope.GetParameter(parameterKey)) ? Local(parameterKey) + ".GetValueOrDefault()" : Local(parameterKey);

    /// <summary>(value &amp; mask) &gt;&gt; shift, for a byte value.</summary>
    public static string Masked(string value, byte mask, int shift) => (mask, shift) switch
    {
        (0xFF, 0) => value,
        (_, 0) => $"({value} & {CSharpText.Hex(mask)})",
        _ => $"(({value} & {CSharpText.Hex(mask)}) >> {CSharpText.Integer(shift)})"
    };

    public static string Change(int change) => change switch
    {
        0 => "",
        > 0 => $" + {CSharpText.Integer(change)}",
        _ => $" - {CSharpText.Integer(-change)}"
    };

    public static string ReadMethod(int width) => width switch
    {
        1 => "TryReadByte",
        2 => "TryReadUInt16",
        3 => "TryReadUInt24",
        _ => "TryReadUInt32"
    };

    public static string WriteMethod(int width) => width switch
    {
        1 => "WriteByte",
        2 => "WriteUInt16",
        3 => "WriteUInt24",
        _ => "WriteUInt32"
    };

    /// <summary>The condition of a parameter, evaluated on the local of its target.</summary>
    public static string Condition(ScopePlan scope, PresenceCondition condition, string targetValue)
        => scope.GetParameter(condition.ParameterKey) is IntegerParameter { Width: > 1 }
            ? $"{targetValue} != 0"
            : $"({targetValue} & {CSharpText.Hex(condition.Mask)}) != 0";

    /// <summary>The name used in exceptions about a parameter: its first member, else the first member it sizes, else its XML name.</summary>
    public static string DisplayName(ScopePlan scope, ParameterModel parameter)
        => scope.GetMembers(parameter.Key).Select(member => member.Name).FirstOrDefault()
           ?? GetSizedMembers(scope, parameter).Select(member => member.Name).FirstOrDefault()
           ?? parameter.XmlName;

    /// <summary>The members of the parameters whose sizes the hidden size fields of <paramref name="parameter"/> store.</summary>
    public static IEnumerable<MemberPlan> GetSizedMembers(ScopePlan scope, ParameterModel parameter)
    {
        IEnumerable<byte> masks = parameter switch
        {
            IntegerParameter => [0xFF],
            StructByteParameter structByte => structByte.Fields.Where(field => field.Kind == FieldKind.Bits).Select(field => field.Mask),
            _ => []
        };

        return masks
            .SelectMany(mask => scope.GetSizedBy(parameter.Key, mask))
            .Select(sized => scope.FindMember(sized.Key))
            .OfType<MemberPlan>();
    }
}
