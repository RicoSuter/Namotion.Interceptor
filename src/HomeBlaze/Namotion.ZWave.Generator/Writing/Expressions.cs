using Namotion.ZWave.Generator.Model;
using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// C# expressions shared by the decode and encode writers.
/// </summary>
internal static class Expressions
{
    public static string Local(int parameterKey) => "p" + CSharpText.Integer(parameterKey);

    public static string Change(int change) => change switch
    {
        0 => "",
        > 0 => $" + {CSharpText.Integer(change)}",
        _ => $" - {CSharpText.Integer(-change)}"
    };

    /// <summary>The condition of a parameter, evaluated on the local of its target.</summary>
    public static string Condition(ScopePlan scope, PresenceCondition condition, string targetValue)
        => scope.GetParameter(condition.ParameterKey) is IntegerParameter { Width: > 1 }
            ? $"{targetValue} != 0"
            : $"({targetValue} & {CSharpText.Hex(condition.Mask)}) != 0";

    /// <summary>The members that give a parameter its value: its own members, then the members of the parameters whose sizes it stores.</summary>
    // They decide whether the parameter is present, so a version that lacks the fields of a STRUCT_BYTE still writes the
    // size of a parameter with a value.
    public static List<MemberPlan> GetValueMembers(ScopePlan scope, ParameterModel parameter)
    {
        IEnumerable<byte> sizeMasks = parameter switch
        {
            IntegerParameter => [0xFF],
            StructByteParameter structByte => structByte.Fields.Where(field => field.Kind == FieldKind.Bits).Select(field => field.Mask),
            _ => []
        };

        return scope.GetMembers(parameter.Key)
            .Concat(sizeMasks
                .SelectMany(mask => scope.GetSizedBy(parameter.Key, mask))
                .Select(sized => scope.FindMember(sized.Key))
                .OfType<MemberPlan>())
            .Distinct()
            .ToList();
    }
}
