using Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Generator.Planning;

/// <summary>
/// Decides which reports implement IZWaveValueReport and which of their members become values.
/// </summary>
internal static class ValueReportPlanner
{
    private const string ReportSuffix = "_REPORT";
    private const string GetSuffix = "_GET";
    private const string ReportsToFollow = "Reports to Follow";

    private static readonly string[] ExcludedReportSuffixes = ["_CAPABILITY_REPORT", "_CAPABILITIES_REPORT", "_LOGGING_REPORT"];
    private static readonly char[] Digits = "0123456789".ToCharArray();

    private sealed record DecimalMembers(MemberPlan Precision, MemberPlan? Scale);

    /// <summary>Plans the values of every report of the command classes.</summary>
    /// <exception cref="InvalidDataException">See <see cref="Plan"/>.</exception>
    public static IReadOnlyList<CommandClassPlan> Apply(IReadOnlyList<CommandClassPlan> plans)
        => plans.Select(plan => plan with
        {
            Commands = plan.Commands.Select(command => command with { ValueReport = Plan(plan.Model, command, plan.Commands, plan.Enums) }).ToList()
        }).ToList();

    /// <summary>
    /// Gets the values of a report, or null for a command that is no report, a report of a left-out command class, a
    /// supported, capability or logging report, an opaque report, or one without a value besides its keys.
    /// </summary>
    /// <exception cref="InvalidDataException">Two values would have the same name, a unit table finds no decimal, or a keys override names no value or applies to a command without values.</exception>
    public static ValueReportPlan? Plan(CommandClassModel commandClass, CommandPlan command, IReadOnlyList<CommandPlan> commands, IReadOnlyList<EnumPlan> enums)
    {
        var plan = IsValueReport(commandClass, command) ? PlanValues(commandClass, command, commands, enums) : null;
        if (plan is null && command.Model.ValueReportKeys is not null)
        {
            throw new InvalidDataException($"The value report keys override for {commandClass.XmlName} {command.Model.XmlName} applies to a command without values.");
        }

        return plan;
    }

    /// <summary>Gets the zwave.xml label of a member: the field name of a field, otherwise the parameter name.</summary>
    public static string GetLabel(MemberPlan member) => member.Field?.XmlName ?? member.Parameter.XmlName;

    private static bool IsValueReport(CommandClassModel commandClass, CommandPlan command)
    {
        if (!commandClass.HasValueReports || command.Scope is null)
        {
            return false;
        }

        var name = command.Model.XmlName;
        return name.EndsWith(ReportSuffix, StringComparison.Ordinal)
               && !name.Contains("_SUPPORTED_", StringComparison.Ordinal)
               && !ExcludedReportSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal));
    }

    private static ValueReportPlan? PlanValues(CommandClassModel commandClass, CommandPlan command, IReadOnlyList<CommandPlan> commands, IReadOnlyList<EnumPlan> enums)
    {
        var scope = command.Scope!;
        var getName = command.Model.XmlName[..^ReportSuffix.Length] + GetSuffix;
        var get = commands.FirstOrDefault(candidate => candidate.Model.XmlName == getName && candidate.Scope is not null);
        var unitTable = ValueUnitTables.Find(commandClass.XmlName, command.Model.XmlName);
        var decimals = FindDecimals(scope);
        if (unitTable is not null && decimals.Count == 0)
        {
            throw new InvalidDataException($"{command.TypeName} has a unit table but no decimal value.");
        }

        var isKey = CreateKeyRule(command, get);
        var values = new List<ReportValuePlan>();
        foreach (var member in scope.Members.Where(member => !IsScaleOrPrecision(member, decimals, unitTable)))
        {
            if (CreateValue(member, isKey(member), decimals, unitTable, enums) is { } value)
            {
                values.Add(value);
            }
        }

        ThrowIfInvalid(commandClass, command, values);
        if (values.TrueForAll(value => value.IsKey))
        {
            return null;
        }

        var parameterlessGet = get is { Scope.Members.Count: 0 } ? get : null;
        return new ValueReportPlan(GetReportLabel(command.Model.Help), values, unitTable is not null) { ParameterlessGet = parameterlessGet };
    }

    // A report field is a key when the Get of the same name has a field of the same label, unless overrides.json names the keys.
    private static Func<MemberPlan, bool> CreateKeyRule(CommandPlan command, CommandPlan? get)
    {
        if (command.Model.ValueReportKeys is { } keys)
        {
            return member => keys.Contains(GetLabel(member), StringComparer.Ordinal);
        }

        var getLabels = get?.Scope!.Members.Select(GetLabel).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        return member => getLabels.Contains(GetLabel(member));
    }

    private static ReportValuePlan? CreateValue(MemberPlan member, bool isKey, Dictionary<MemberPlan, DecimalMembers> decimals, ValueUnitTable? unitTable, IReadOnlyList<EnumPlan> enums)
    {
        var label = GetLabel(member);
        if (decimals.TryGetValue(member, out var decimalMembers))
        {
            return CreateDecimal(label, member, isKey, decimalMembers, unitTable);
        }

        if (member.Parameter is not (IntegerParameter or StructByteParameter) || string.Equals(label, ReportsToFollow, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new ReportValuePlan(label, member.Field?.Kind == FieldKind.Flag ? ReportValueKind.Flag : ReportValueKind.Number, member, isKey)
        {
            Enum = member.HasEnum ? enums.Single(enumPlan => enumPlan.Name == member.TypeName) : null
        };
    }

    private static ReportValuePlan CreateDecimal(string label, MemberPlan member, bool isKey, DecimalMembers decimalMembers, ValueUnitTable? unitTable) => new(label, ReportValueKind.Decimal, member, isKey)
    {
        Precision = decimalMembers.Precision,
        ScaleExpression = unitTable?.ScaleExpression ?? decimalMembers.Scale?.Name
    };

    private static bool IsScaleOrPrecision(MemberPlan member, Dictionary<MemberPlan, DecimalMembers> decimals, ValueUnitTable? unitTable)
        => decimals.Values.Any(value => value.Precision == member || value.Scale == member)
           || unitTable?.ScaleFields.Contains(GetLabel(member), StringComparer.Ordinal) == true;

    // A value block whose size field shares its byte with a precision field is a decimal, with the scale field of that
    // byte when it has one.
    private static Dictionary<MemberPlan, DecimalMembers> FindDecimals(ScopePlan scope)
    {
        var decimals = new Dictionary<MemberPlan, DecimalMembers>();
        foreach (var bytes in scope.Parameters.OfType<BytesParameter>())
        {
            if (FindDecimal(scope, bytes) is { } members && scope.FindMember(bytes.Key) is { } value)
            {
                decimals[value] = members;
            }
        }

        return decimals;
    }

    private static DecimalMembers? FindDecimal(ScopePlan scope, BytesParameter bytes)
    {
        if (bytes.Size is not ReferencedSize size || scope.GetParameter(size.ParameterKey) is not StructByteParameter structByte)
        {
            return null;
        }

        var precision = structByte.Fields.FirstOrDefault(IsPrecision);
        if (precision is null || scope.FindMember(structByte.Key, precision.Mask) is not { } precisionMember)
        {
            return null;
        }

        var scale = structByte.Fields.FirstOrDefault(IsScale);
        return new DecimalMembers(precisionMember, scale is null ? null : scope.FindMember(structByte.Key, scale.Mask));
    }

    // "Precision", "Precision 1", "Flow Precision".
    private static bool IsPrecision(FieldModel field)
        => field.Kind == FieldKind.Bits && ZWaveNames.ToPascalCase(field.XmlName).TrimEnd(Digits).EndsWith("Precision", StringComparison.Ordinal);

    // "Scale", "Scale 2", "Flow Scale", "Scale bits 10"; an enum in Humidity Control Setpoint.
    private static bool IsScale(FieldModel field)
        => field.Kind != FieldKind.Flag && ZWaveNames.ToPascalCase(field.XmlName).Contains("Scale", StringComparison.Ordinal);

    private static void ThrowIfInvalid(CommandClassModel commandClass, CommandPlan command, List<ReportValuePlan> values)
    {
        var duplicate = values.GroupBy(value => value.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidDataException($"{command.TypeName} would have two values named {duplicate.Key}.");
        }

        var unknownKey = command.Model.ValueReportKeys?.FirstOrDefault(key => values.TrueForAll(value => value.Name != key));
        if (unknownKey is not null)
        {
            throw new InvalidDataException($"The value report keys override for {commandClass.XmlName} {command.Model.XmlName} names '{unknownKey}', which is no value of the report.");
        }
    }

    private static string GetReportLabel(string help) => help.EndsWith(" Report", StringComparison.Ordinal) ? help[..^" Report".Length] : help;
}
