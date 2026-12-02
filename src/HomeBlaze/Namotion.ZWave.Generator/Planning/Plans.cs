using Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Generator.Planning;

/// <summary>Identifies a member: a whole parameter (field mask 0) or one field of a STRUCT_BYTE.</summary>
internal readonly record struct MemberKey(int ParameterKey, byte FieldMask);

/// <summary>A property of a generated record.</summary>
internal sealed record MemberPlan(MemberKey Key, ParameterModel Parameter, FieldModel? Field, string Name, string TypeName, bool IsNullable, string Summary)
{
    public string DeclaredType => IsNullable ? TypeName + "?" : TypeName;

    /// <summary>Gets whether an enum was planned for the member.</summary>
    public bool HasEnum { get; init; }

    /// <summary>Gets whether the type is a plain integer rather than an enum, a bool or ZWaveCommandClassId.</summary>
    public bool IsInteger => !HasEnum && (Field is null ? Parameter is IntegerParameter { IsCommandClassReference: false } : Field.Kind != FieldKind.Flag);
}

internal sealed record EnumMemberPlan(string Name, byte Value, string Summary);

internal sealed record EnumPlan(string Name, string Summary, IReadOnlyList<EnumMemberPlan> Members);

/// <summary>
/// A generated record: a command, or the entry of a group. <see cref="BaseVersion"/> is the version whose parameters are required
/// (<see cref="LayoutValidator.GroupBaseVersion"/> in a group).
/// </summary>
internal sealed class ScopePlan
{
    public required string TypeName { get; init; }

    public required string Summary { get; init; }

    public required IReadOnlyList<ParameterModel> Parameters { get; init; }

    public required byte BaseVersion { get; init; }

    public required IReadOnlyList<MemberPlan> Members { get; init; }

    public required IReadOnlyDictionary<int, ScopePlan> Groups { get; init; }

    public bool IsOptional(ParameterModel parameter) => LayoutValidator.IsOptional(parameter, BaseVersion);

    public ParameterModel GetParameter(int key) => Parameters.Single(parameter => parameter.Key == key);

    public MemberPlan? FindMember(int parameterKey, byte fieldMask = 0) => Members.FirstOrDefault(member => member.Key == new MemberKey(parameterKey, fieldMask));

    public IEnumerable<MemberPlan> GetMembers(int parameterKey) => Members.Where(member => member.Key.ParameterKey == parameterKey);

    public IReadOnlyList<ParameterModel> GetSizedBy(int parameterKey, byte mask) => LayoutValidator.GetSizedBy(Parameters, parameterKey, mask).ToList();

    public bool IsConditionTarget(int parameterKey) => Parameters.Any(parameter => parameter.Condition?.ParameterKey == parameterKey);
}

/// <summary>A command; <see cref="Scope"/> is null for an opaque command.</summary>
internal sealed record CommandPlan(CommandModel Model, string TypeName, ScopePlan? Scope);

internal sealed record CommandClassPlan(CommandClassModel Model, string Name, IReadOnlyList<EnumPlan> Enums, IReadOnlyList<CommandPlan> Commands);
