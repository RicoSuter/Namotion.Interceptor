using Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Generator.Planning;

/// <summary>
/// Decides which reports implement IZWaveValueReport and which of their members become values.
/// </summary>
internal static class ValueReportPlanner
{
    private const string ReportSuffix = "_REPORT";
    private const string GetSuffix = "_GET";
    private const string CommandClassPrefix = "Command Class ";
    private const string RecordSuffix = "Report";

    // Duration is an encoded transition time, not a reading.
    private static readonly string[] LeftOutLabels = ["Reports to Follow", "Not Used", "Duration"];
    private static readonly string[] ExcludedReportSuffixes = ["_CAPABILITY_REPORT", "_CAPABILITIES_REPORT", "_LOGGING_REPORT", "_LOG_REPORT", "_CONFIGURATION_REPORT", "_CONFIG_REPORT"];

    // zwave.xml names placeholder values ("ReservedA", "not supported1", "Not to be used"), which get no text, like an unknown value.
    private static readonly string[] PlaceholderLabelPrefixes = ["Reserved", "not supported", "Not to be used"];

    // A key with one of these placeholders gives its report no values. Meters send rate type 0 ("Not to be used"), as the
    // bits were reserved and zero in version 1, so that one keeps its values.
    private static readonly string[] EmptyReportPlaceholderPrefixes = ["Reserved", "not supported"];

    private static readonly char[] Digits = "0123456789".ToCharArray();

    private sealed record DecimalMembers(MemberPlan Precision, MemberPlan? Scale, MemberPlan? Size);

    /// <summary>Plans the values of every report of the command classes.</summary>
    /// <exception cref="InvalidDataException">
    /// Two values of a report would have the same name, a unit table finds no decimal or names a scale field the report
    /// lacks, the size byte of a decimal has two precision or two scale fields, a precision field has no size field in its
    /// byte, or a keys override names no value or applies to a command without values.
    /// </exception>
    public static IReadOnlyList<CommandClassPlan> Apply(IReadOnlyList<CommandClassPlan> plans)
        => plans.Select(plan =>
        {
            var labels = plan.Enums.ToDictionary(enumPlan => enumPlan.Name, CreateLabels, StringComparer.Ordinal);
            return plan with
            {
                Commands = plan.Commands.Select(command => command with { ValueReport = Plan(plan.Model, command, plan.Commands, labels) }).ToList()
            };
        }).ToList();

    private static EnumLabelsPlan CreateLabels(EnumPlan enumPlan)
        => new(
            enumPlan.Name,
            enumPlan.Members.Where(member => !StartsWithAny(member, PlaceholderLabelPrefixes)).ToList(),
            enumPlan.Members.Where(member => StartsWithAny(member, EmptyReportPlaceholderPrefixes)).ToList(),
            enumPlan.ReservedGaps);

    private static bool StartsWithAny(EnumMemberPlan member, string[] prefixes)
        => prefixes.Any(prefix => member.Summary.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    // Null for a command that is no report, a report of a left-out command class, a left-out report, a supported,
    // capability, log or configuration report, an opaque report, or one without a value besides its keys.
    private static ValueReportPlan? Plan(CommandClassModel commandClass, CommandPlan command, IReadOnlyList<CommandPlan> commands, Dictionary<string, EnumLabelsPlan> labels)
    {
        var plan = IsValueReport(commandClass, command) ? PlanValues(commandClass, command, commands, labels) : null;
        if (plan is null && command.Model.ValueReportKeys is not null)
        {
            throw new InvalidDataException($"The value report keys override for {commandClass.XmlName} {command.Model.XmlName} applies to a command without values.");
        }

        return plan;
    }

    private static string GetLabel(MemberPlan member) => member.Field?.XmlName ?? member.Parameter.XmlName;

    private static bool IsValueReport(CommandClassModel commandClass, CommandPlan command)
    {
        if (!commandClass.HasValueReports || command.Model.IsValueReportExcluded || command.Scope is null)
        {
            return false;
        }

        var name = command.Model.XmlName;
        return name.EndsWith(ReportSuffix, StringComparison.Ordinal)
               && !name.Contains("_SUPPORTED_", StringComparison.Ordinal)
               && !ExcludedReportSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal));
    }

    private static ValueReportPlan? PlanValues(CommandClassModel commandClass, CommandPlan command, IReadOnlyList<CommandPlan> commands, Dictionary<string, EnumLabelsPlan> labels)
    {
        var scope = command.Scope!;
        var getName = command.Model.XmlName[..^ReportSuffix.Length] + GetSuffix;
        var get = commands.FirstOrDefault(candidate => candidate.Model.XmlName == getName && candidate.Scope is not null);
        var unitTable = ValueUnitTables.Find(commandClass.XmlName, command.Model.XmlName);
        var missingScaleField = unitTable?.ScaleFields.FirstOrDefault(label => !scope.Members.Any(member => GetLabel(member) == label));
        if (missingScaleField is not null)
        {
            throw new InvalidDataException($"The unit table of {command.TypeName} names the scale field '{missingScaleField}', which the report lacks.");
        }

        var decimals = FindDecimals(scope);
        ThrowIfPrecisionWithoutSize(command, scope, decimals);
        if (unitTable is not null && decimals.Count == 0)
        {
            throw new InvalidDataException($"{command.TypeName} has a unit table but no decimal value.");
        }

        var isKey = CreateKeyRule(command, get);
        var values = new List<ReportValuePlan>();
        foreach (var member in scope.Members.Where(member => !IsScaleOrPrecision(member, decimals, unitTable)))
        {
            if (CreateValue(member, isKey(member), decimals, unitTable, labels) is { } value)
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
        return new ValueReportPlan(GetReportId(command.TypeName), GetReportLabel(command.Model.Help), values, unitTable is not null) { ParameterlessGet = parameterlessGet };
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

    private static ReportValuePlan? CreateValue(MemberPlan member, bool isKey, Dictionary<MemberPlan, DecimalMembers> decimals, ValueUnitTable? unitTable, Dictionary<string, EnumLabelsPlan> labels)
    {
        var label = GetLabel(member);
        if (decimals.TryGetValue(member, out var decimalMembers))
        {
            return new ReportValuePlan(label, ReportValueKind.Decimal, member, isKey)
            {
                Precision = decimalMembers.Precision,
                Size = decimalMembers.Size,
                ScaleExpression = unitTable?.ScaleExpression ?? decimalMembers.Scale?.Name
            };
        }

        if (member.Parameter is not (IntegerParameter or StructByteParameter) || LeftOutLabels.Contains(label, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        return new ReportValuePlan(label, member.Field is { Kind: FieldKind.Flag } ? ReportValueKind.Flag : ReportValueKind.Number, member, isKey)
        {
            Labels = member.HasEnum ? labels[member.TypeName] : null
        };
    }

    private static bool IsScaleOrPrecision(MemberPlan member, Dictionary<MemberPlan, DecimalMembers> decimals, ValueUnitTable? unitTable)
        => decimals.Values.Any(value => value.Precision == member || value.Scale == member || value.Size == member)
           || unitTable?.ScaleFields.Contains(GetLabel(member), StringComparer.Ordinal) == true;

    // A value block whose size field shares its byte with a precision field is a decimal, with the scale field of that
    // byte when it has one. A block that takes the rest of the report (HRV Status) has its size field in the byte before it.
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
        var structByte = FindSizeByte(scope, bytes);
        if (structByte is null
            || FindSingleField(scope, structByte, field => IsBitsEndingIn(field, "Precision"), "precision") is not { } precision
            || scope.FindMember(structByte.Key, precision.Mask) is not { } precisionMember)
        {
            return null;
        }

        var scale = FindSingleField(scope, structByte, IsScale, "scale");
        var size = bytes.Size is RestSize ? structByte.Fields.First(field => IsBitsEndingIn(field, "Size")) : null;
        return new DecimalMembers(
            precisionMember,
            scale is null ? null : scope.FindMember(structByte.Key, scale.Mask),
            size is null ? null : scope.FindMember(structByte.Key, size.Mask));
    }

    // An integer next to its own precision field, as in the tariff classes, needs hand-written support to be read right.
    private static void ThrowIfPrecisionWithoutSize(CommandPlan command, ScopePlan scope, Dictionary<MemberPlan, DecimalMembers> decimals)
    {
        var precision = scope.Members.FirstOrDefault(member => member.Field is { } field && IsBitsEndingIn(field, "Precision") && !decimals.Values.Any(value => value.Precision == member));
        if (precision is not null)
        {
            throw new InvalidDataException($"{command.TypeName} has the precision field '{GetLabel(precision)}', which belongs to no decimal value (a size field in its byte is missing or does not size a bytes parameter); leave its command class out of the value reports.");
        }
    }

    private static FieldModel? FindSingleField(ScopePlan scope, StructByteParameter structByte, Func<FieldModel, bool> predicate, string kind)
    {
        var fields = structByte.Fields.Where(predicate).Take(2).ToList();
        if (fields.Count > 1)
        {
            throw new InvalidDataException($"The byte {structByte.XmlName} of {scope.TypeName} has more than one {kind} field.");
        }

        return fields.FirstOrDefault();
    }

    private static StructByteParameter? FindSizeByte(ScopePlan scope, BytesParameter bytes)
    {
        if (bytes.Size is ReferencedSize size)
        {
            return scope.GetParameter(size.ParameterKey) as StructByteParameter;
        }

        var previous = scope.Parameters.TakeWhile(parameter => !ReferenceEquals(parameter, bytes)).LastOrDefault();
        return bytes.Size is RestSize && previous is StructByteParameter structByte && structByte.Fields.Any(field => IsBitsEndingIn(field, "Size")) ? structByte : null;
    }

    // "Precision", "Precision 1", "Flow Precision"; "Size", "Size 1", "Flow Size".
    private static bool IsBitsEndingIn(FieldModel field, string suffix)
        => field.Kind == FieldKind.Bits && ZWaveNames.ToPascalCase(field.XmlName).TrimEnd(Digits).EndsWith(suffix, StringComparison.Ordinal);

    // "Scale", "Scale 2", "Flow Scale", "Scale bits 10"; an enum in Humidity Control Setpoint.
    private static bool IsScale(FieldModel field)
        => field.Kind != FieldKind.Flag && ZWaveNames.ToPascalCase(field.XmlName).Contains("Scale", StringComparison.Ordinal);

    private static void ThrowIfInvalid(CommandClassModel commandClass, CommandPlan command, List<ReportValuePlan> values)
    {
        var duplicate = values.GroupBy(value => value.Label, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidDataException($"{command.TypeName} would have two values named {duplicate.Key}.");
        }

        var unknownKey = command.Model.ValueReportKeys?.FirstOrDefault(key => values.TrueForAll(value => value.Label != key));
        if (unknownKey is not null)
        {
            throw new InvalidDataException($"The value report keys override for {commandClass.XmlName} {command.Model.XmlName} names '{unknownKey}', which is no value of the report.");
        }
    }

    private static string GetReportId(string typeName)
        => typeName.EndsWith(RecordSuffix, StringComparison.Ordinal) ? typeName[..^RecordSuffix.Length] : typeName;

    // Some helps have two spaces before "Report", and one starts with "Command Class ".
    private static string GetReportLabel(string help)
    {
        var label = help.EndsWith(" Report", StringComparison.Ordinal) ? help[..^" Report".Length] : help;
        label = label.StartsWith(CommandClassPrefix, StringComparison.Ordinal) ? label[CommandClassPrefix.Length..] : label;
        return label.TrimEnd();
    }
}
