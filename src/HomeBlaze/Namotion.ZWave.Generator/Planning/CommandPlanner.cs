using System.Text.RegularExpressions;
using Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Generator.Planning;

/// <summary>
/// Plans the generated types of every command class.
/// </summary>
internal static partial class CommandPlanner
{
    private static readonly HashSet<string> RecordMemberNames = new(StringComparer.Ordinal)
    {
        "CommandClassId", "CommandId", "MinimumVersion", "TryDecode", "EncodePayload", "Encode", "TryDecodeList", "EqualityContract",
        IdentityCommandClass, IdentityCommand
    };

    // The names of the IZWaveCommand members that identify the record's own command.
    private const string IdentityCommandClass = "CommandClass";
    private const string IdentityCommand = "Command";

    private sealed record Candidate(MemberKey Key, ParameterModel Parameter, FieldModel? Field, string Name)
    {
        public string Name { get; set; } = Name;
    }

    /// <exception cref="InvalidDataException">Two generated types or two members of one record would get the same name.</exception>
    public static IReadOnlyList<CommandClassPlan> Plan(IReadOnlyList<CommandClassModel> commandClasses)
    {
        var recordTypeNames = commandClasses
            .SelectMany(commandClass => commandClass.Commands.Select(command => ZWaveNames.CommandTypeName(ZWaveNames.CommandClassName(commandClass.XmlName), command.XmlName)))
            .ToHashSet(StringComparer.Ordinal);
        var plans = commandClasses.Select(commandClass => PlanCommandClass(commandClass, recordTypeNames)).ToList();
        ThrowIfTypeNamesCollide(plans);
        return plans;
    }

    private static CommandClassPlan PlanCommandClass(CommandClassModel model, IReadOnlySet<string> recordTypeNames)
    {
        var name = ZWaveNames.CommandClassName(model.XmlName);
        var enums = EnumPlanner.Plan(name, model, recordTypeNames);
        var commands = model.Commands.Select(command =>
        {
            var typeName = ZWaveNames.CommandTypeName(name, command.XmlName);
            return new CommandPlan(command, typeName, command.IsOpaque ? null : PlanScope(typeName, command.Help, command.Parameters, command.MinimumVersion, enums));
        }).ToList();
        return new CommandClassPlan(model, name, enums.Plans, commands);
    }

    private static ScopePlan PlanScope(string typeName, string summary, IReadOnlyList<ParameterModel> parameters, byte baseVersion, EnumNames enums)
    {
        var candidates = new List<Candidate>();
        var groups = new Dictionary<int, ScopePlan>();
        foreach (var parameter in parameters)
        {
            switch (parameter)
            {
                case IntegerParameter integer when !ZWaveNames.IsReserved(integer.XmlName) && !IsSizeField(parameters, integer.Key, 0xFF):
                    candidates.Add(new Candidate(new MemberKey(integer.Key, 0), integer, null, ZWaveNames.ToPascalCase(integer.XmlName)));
                    break;
                case StructByteParameter structByte:
                    candidates.AddRange(structByte.Fields
                        .Where(field => !ZWaveNames.IsReserved(field.XmlName) && !(field.Kind == FieldKind.Bits && IsSizeField(parameters, structByte.Key, field.Mask)))
                        .Select(field => new Candidate(new MemberKey(structByte.Key, field.Mask), structByte, field, ZWaveNames.ToPascalCase(field.XmlName))));
                    break;
                case BytesParameter bytes:
                    candidates.Add(new Candidate(new MemberKey(bytes.Key, 0), bytes, null, ZWaveNames.ToPascalCase(bytes.XmlName)));
                    break;
                case GroupParameter group:
                    var (propertyName, groupTypeName) = EnumPlanner.GetGroupNames(typeName, group, parameters);
                    groups[group.Key] = PlanScope(groupTypeName, $"An entry of {group.XmlName} in {summary}", group.Parameters, LayoutValidator.GroupBaseVersion, enums);
                    candidates.Add(new Candidate(new MemberKey(group.Key, 0), group, null, propertyName));
                    break;
            }
        }

        ResolveNames(candidates, typeName);
        var members = candidates
            .Select(candidate => new MemberPlan(
                candidate.Key, candidate.Parameter, candidate.Field, candidate.Name,
                GetTypeName(candidate, typeName, enums, groups),
                LayoutValidator.IsOptional(candidate.Parameter, baseVersion),
                GetSummary(candidate, baseVersion, parameters)))
            .ToList();

        return new ScopePlan
        {
            TypeName = typeName,
            Summary = summary,
            Parameters = parameters,
            BaseVersion = baseVersion,
            Members = members,
            Groups = groups
        };
    }

    private static void ResolveNames(List<Candidate> candidates, string typeName)
    {
        foreach (var candidate in GetDuplicates(candidates).Where(candidate => candidate.Field is not null))
        {
            candidate.Name = ZWaveNames.ToPascalCase(candidate.Parameter.XmlName) + candidate.Name;
        }

        // Parameters such as "User Identifier (MSB)" and "User Identifier (LSB)" differ only in the parenthesized text that names drop.
        foreach (var candidate in GetDuplicates(candidates).Where(candidate => candidate is { Field: null, Parameter: not GroupParameter }))
        {
            candidate.Name = ZWaveNames.ToPascalCase(candidate.Parameter.XmlName.Replace('(', ' ').Replace(')', ' '));
        }

        RenameCommandReferences(candidates);
        var collision = candidates.GroupBy(candidate => candidate.Name).FirstOrDefault(group => group.Count() > 1);
        if (collision is not null)
        {
            throw new InvalidDataException($"{typeName} would have two members named {collision.Key}.");
        }

        foreach (var candidate in candidates.Where(candidate => candidate.Name == typeName || RecordMemberNames.Contains(candidate.Name)))
        {
            candidate.Name += "Value";
        }
    }

    // A member named like the IZWaveCommand identity would shadow it with another meaning: the command class and command
    // of an encapsulated command, or a list of command classes. Any other such member gets the Value suffix. A whole
    // encapsulated command is EncapsulatedCommandBytes, apart from the command ID that EncapsulatedCommand names.
    private static void RenameCommandReferences(List<Candidate> candidates)
    {
        foreach (var candidate in candidates.Where(candidate => candidate is { Field: null, Parameter: BytesParameter { Reference: ParameterReference.EncapsulatedCommand } }))
        {
            candidate.Name = "Encapsulated" + IdentityCommand + "Bytes";
        }

        var carriesCommand = candidates.Any(candidate => candidate is { Field: null, Parameter.Reference: ParameterReference.CommandData });
        foreach (var candidate in candidates.Where(candidate => candidate is { Field: null, Name: IdentityCommandClass or IdentityCommand }))
        {
            candidate.Name = candidate.Parameter switch
            {
                IntegerParameter { IsCommandClassReference: true } when carriesCommand && candidate.Name == IdentityCommandClass => "Encapsulated" + IdentityCommandClass,
                IntegerParameter { Width: 1, Reference: ParameterReference.Command } when carriesCommand && candidate.Name == IdentityCommand => "Encapsulated" + IdentityCommand,
                BytesParameter { Reference: ParameterReference.CommandClass } when candidate.Name == IdentityCommandClass => "CommandClassList",
                _ => candidate.Name
            };
        }
    }

    private static List<Candidate> GetDuplicates(List<Candidate> candidates)
        => candidates.GroupBy(candidate => candidate.Name).Where(group => group.Count() > 1).SelectMany(group => group).ToList();

    private static string GetTypeName(Candidate candidate, string scopeTypeName, EnumNames enums, Dictionary<int, ScopePlan> groups)
    {
        var enumName = enums.Find(scopeTypeName, candidate.Key);
        return candidate switch
        {
            { Field: { Kind: FieldKind.Flag } } => "bool",
            { Field: { } } => enumName ?? "byte",
            { Parameter: IntegerParameter integer } => enumName ?? (integer.IsCommandClassReference ? "ZWaveCommandClassId" : GetIntegerType(integer.Width)),
            { Parameter: BytesParameter } => "ReadOnlyMemory<byte>",
            { Parameter: GroupParameter group } => $"ImmutableArray<{groups[group.Key].TypeName}>",
            _ => throw new InvalidOperationException($"No type for {candidate.Name}.")
        };
    }

    public static string GetIntegerType(int width) => width switch
    {
        1 => "byte",
        2 => "ushort",
        _ => "uint"
    };

    private static string GetSummary(Candidate candidate, byte baseVersion, IReadOnlyList<ParameterModel> parameters)
    {
        var parameter = candidate.Parameter;
        var text = GetSummaryName(candidate) + GetVersionText(candidate, baseVersion);
        if (parameter.Condition is { } condition)
        {
            var target = parameters.Single(candidateParameter => candidateParameter.Key == condition.ParameterKey);
            text += target is IntegerParameter { Width: > 1 }
                ? $". Present only when {target.XmlName} is not 0"
                : $". Present only when the bits 0x{condition.Mask:X2} of {target.XmlName} are set";
        }

        return text + ".";
    }

    private static string GetSummaryName(Candidate candidate) => candidate.Field switch
    {
        null => candidate.Parameter.XmlName,
        { } field when IsContainerName(candidate.Parameter.XmlName) => field.XmlName,
        { } field => $"{field.XmlName} ({candidate.Parameter.XmlName})"
    };

    private static string GetVersionText(Candidate candidate, byte baseVersion)
    {
        var text = "";
        var minimumVersion = Math.Max(candidate.Parameter.MinimumVersion, candidate.Field?.MinimumVersion ?? 0);
        if (minimumVersion > baseVersion && baseVersion != LayoutValidator.GroupBaseVersion)
        {
            text += $". Available from version {minimumVersion}";
        }

        if (candidate.Field is { Kind: not FieldKind.Flag } field)
        {
            var runs = field.GetMaskRuns();
            text += string.Concat(runs.Zip(runs.Skip(1), (run, next) => $". At most {run.Mask >> field.Shift} before version {next.Version}"));
        }

        return text;
    }

    // A STRUCT_BYTE named only by its position ("Properties1", "Level2") tells the reader nothing about its field.
    private static bool IsContainerName(string xmlName) => ContainerName().IsMatch(xmlName);

    [GeneratedRegex("^(Properties|Level)[0-9]*$")]
    private static partial Regex ContainerName();

    private static bool IsSizeField(IReadOnlyList<ParameterModel> parameters, int parameterKey, byte mask)
        => LayoutValidator.GetSizedBy(parameters, parameterKey, mask).Any();

    private static void ThrowIfTypeNamesCollide(IReadOnlyList<CommandClassPlan> plans)
    {
        var typeNames = plans.SelectMany(plan => plan.Enums.Select(enumPlan => enumPlan.Name)
            .Concat(plan.Commands.Select(command => command.TypeName))
            .Concat(plan.Commands.Where(command => command.Scope is not null).SelectMany(command => command.Scope!.Groups.Values.Select(group => group.TypeName))));
        var collision = typeNames.GroupBy(name => name, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (collision is not null)
        {
            throw new InvalidDataException($"Two generated types would be named {collision.Key}.");
        }
    }
}
