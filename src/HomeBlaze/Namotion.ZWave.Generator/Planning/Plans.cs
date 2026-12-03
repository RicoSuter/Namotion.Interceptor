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

internal sealed record EnumPlan(string Name, string Summary, IReadOnlyList<EnumMemberPlan> Members)
{
    /// <summary>Gets the reserved gaps of the field, which are no members, see <see cref="FieldModel.EnumGaps"/>.</summary>
    public IReadOnlyList<byte> ReservedGaps { get; init; } = [];
}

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
internal sealed record CommandPlan(CommandModel Model, string TypeName, ScopePlan? Scope)
{
    /// <summary>Gets the values of a report that implements IZWaveValueReport, or null.</summary>
    public ValueReportPlan? ValueReport { get; init; }
}

/// <summary>How a value of a report is read from its record.</summary>
internal enum ReportValueKind
{
    /// <summary>An integer, bits or an enum.</summary>
    Number,

    /// <summary>A flag, 1 or 0.</summary>
    Flag,

    /// <summary>A value block divided by 10^precision.</summary>
    Decimal
}

/// <summary>
/// A value of a report: one member, or for <see cref="ReportValueKind.Decimal"/> the value block with its precision and
/// scale, which are no values of their own.
/// </summary>
internal sealed record ReportValuePlan(string Label, ReportValueKind Kind, MemberPlan Member, bool IsKey)
{
    /// <summary>Gets the labels of the member's enum, which are its texts, or null when it has no enum.</summary>
    public EnumLabelsPlan? Labels { get; init; }

    /// <summary>Gets the precision of a decimal, or null for other kinds.</summary>
    public MemberPlan? Precision { get; init; }

    /// <summary>Gets the size field of a decimal whose value block takes the rest of the report, or null.</summary>
    public MemberPlan? Size { get; init; }

    /// <summary>Gets the C# expression of the scale of a decimal, or null when it has none.</summary>
    public string? ScaleExpression { get; init; }
}

/// <summary>
/// The labels of an enum that values of reports give as text. One instance per enum and command class.
/// </summary>
/// <param name="EnumName">The name of the enum.</param>
/// <param name="Members">The members without the placeholders, such as "ReservedA".</param>
/// <param name="EmptyReportPlaceholders">
/// The placeholders that give a report no values when a key has them, such as "not supported"; not "Not to be used",
/// which nodes send where an earlier version had reserved bits.
/// </param>
/// <param name="EmptyReportPlaceholderGaps">The reserved gaps of the enum, see <see cref="EnumPlan.ReservedGaps"/>, which give a report no values when a key has them.</param>
internal sealed record EnumLabelsPlan(string EnumName, IReadOnlyList<EnumMemberPlan> Members, IReadOnlyList<EnumMemberPlan> EmptyReportPlaceholders, IReadOnlyList<byte> EmptyReportPlaceholderGaps)
{
    /// <summary>Gets whether a key with this enum can give a report no values.</summary>
    public bool HasEmptyReportPlaceholders => EmptyReportPlaceholders.Count > 0 || EmptyReportPlaceholderGaps.Count > 0;
}

/// <summary>
/// The values of a report, in the order of its members, and the parameterless Get that the refresh sends for it.
/// </summary>
/// <param name="Id">The record name without "Report", such as "ThermostatSetpoint".</param>
/// <param name="Label">The command's help text without "Report", such as "Thermostat Setpoint".</param>
/// <param name="Values">The values, keys included, in the order of the record's members.</param>
/// <param name="HasUnitTable">Whether the record's ScaleDefinition gives the unit of its decimals.</param>
internal sealed record ValueReportPlan(string Id, string Label, IReadOnlyList<ReportValuePlan> Values, bool HasUnitTable)
{
    /// <summary>Gets the Get of the report when it has no members, or null.</summary>
    public CommandPlan? ParameterlessGet { get; init; }
}

internal sealed record CommandClassPlan(CommandClassModel Model, string Name, IReadOnlyList<EnumPlan> Enums, IReadOnlyList<CommandPlan> Commands);
