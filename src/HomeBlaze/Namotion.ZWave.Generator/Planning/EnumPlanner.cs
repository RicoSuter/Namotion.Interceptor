using Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Generator.Planning;

/// <summary>
/// The enums of one command class and the enum type of each member that has one.
/// </summary>
internal sealed class EnumNames(IReadOnlyDictionary<(string Scope, MemberKey Member), string> names, IReadOnlyList<EnumPlan> plans)
{
    public IReadOnlyList<EnumPlan> Plans => plans;

    public string? Find(string scopeTypeName, MemberKey member) => names.GetValueOrDefault((scopeTypeName, member));
}

internal static class EnumPlanner
{
    private sealed record EnumSource(string CommandTypeName, string ScopeTypeName, MemberKey Member, string FieldXmlName, IReadOnlyList<(string Name, byte Value)> Values)
    {
        public string FieldName { get; } = ZWaveNames.ToPascalCase(FieldXmlName);

        public string Signature { get; } = string.Join('|', Values.Select(value => $"{value.Name}={value.Value}"));
    }

    public static EnumNames Plan(string commandClassName, CommandClassModel model, IReadOnlySet<string> recordTypeNames)
    {
        var sources = model.Commands
            .Where(command => !command.IsOpaque)
            .SelectMany(command =>
            {
                var typeName = ZWaveNames.CommandTypeName(commandClassName, command.XmlName);
                return CollectSources(typeName, typeName, command.Parameters);
            })
            .ToList();

        var names = new Dictionary<(string, MemberKey), string>();
        var plans = new Dictionary<string, (EnumPlan Plan, string Signature)>(StringComparer.Ordinal);
        foreach (var byField in sources.GroupBy(source => source.FieldName))
        {
            var isShared = byField.Select(source => source.Signature).Distinct().Count() == 1;
            foreach (var source in byField)
            {
                var name = GetEnumName(commandClassName, source, isShared, recordTypeNames);
                if (!plans.TryGetValue(name, out var existing))
                {
                    plans[name] = (CreatePlan(name, source), source.Signature);
                }
                else if (existing.Signature != source.Signature)
                {
                    throw new InvalidDataException($"Two enums with different values would be named {name}.");
                }

                names[(source.ScopeTypeName, source.Member)] = name;
            }
        }

        return new EnumNames(names, plans.Values.Select(entry => entry.Plan).OrderBy(plan => plan.Name, StringComparer.Ordinal).ToList());
    }

    private static string GetEnumName(string commandClassName, EnumSource source, bool isShared, IReadOnlySet<string> recordTypeNames)
    {
        string name;
        if (!isShared)
        {
            name = source.CommandTypeName + source.FieldName;
        }
        else
        {
            name = source.FieldName.StartsWith(commandClassName, StringComparison.Ordinal) ? source.FieldName : commandClassName + source.FieldName;
        }

        return recordTypeNames.Contains(name) ? name + "Value" : name;
    }

    /// <summary>
    /// Gets the type name of a group's entry record and the name of its property.
    /// </summary>
    public static (string PropertyName, string TypeName) GetGroupNames(string ownerTypeName, GroupParameter group, IReadOnlyList<ParameterModel> siblings)
    {
        var name = ZWaveNames.ToPascalCase(group.XmlName);
        if (IsUnnamedGroup(name))
        {
            var unnamedGroups = siblings.OfType<GroupParameter>().Count(sibling => IsUnnamedGroup(ZWaveNames.ToPascalCase(sibling.XmlName)));
            var suffix = unnamedGroups > 1 ? name[2..] : "";
            return ("Entries" + suffix, ownerTypeName + "Entry" + suffix);
        }

        return (name.EndsWith('s') ? name : name + "s", ownerTypeName + name);
    }

    private static bool IsUnnamedGroup(string pascalCaseName)
        => pascalCaseName.StartsWith("Vg", StringComparison.Ordinal) && pascalCaseName[2..].All(char.IsAsciiDigit);

    private static IEnumerable<EnumSource> CollectSources(string commandTypeName, string scopeTypeName, IReadOnlyList<ParameterModel> parameters)
    {
        foreach (var parameter in parameters)
        {
            switch (parameter)
            {
                case IntegerParameter integer when integer.Values.Count > 0 && !IsReserved(integer.XmlName) && HasNamedValue(integer.Values.Select(value => value.Name)):
                    yield return new EnumSource(commandTypeName, scopeTypeName, new MemberKey(integer.Key, 0), integer.XmlName, integer.Values.Select(value => (value.Name, value.Value)).ToList());
                    break;
                case StructByteParameter structByte:
                    foreach (var field in structByte.Fields.Where(field => field.Kind == FieldKind.Enum && !IsReserved(field.XmlName) && HasNamedValue(field.EnumValues)))
                    {
                        yield return new EnumSource(commandTypeName, scopeTypeName, new MemberKey(structByte.Key, field.Mask), field.XmlName, field.EnumValues.Select((value, index) => (value, (byte)index)).ToList());
                    }

                    break;
                case GroupParameter group:
                    var (_, groupTypeName) = GetGroupNames(scopeTypeName, group, parameters);
                    foreach (var source in CollectSources(commandTypeName, groupTypeName, group.Parameters))
                    {
                        yield return source;
                    }

                    break;
            }
        }
    }

    private static EnumPlan CreatePlan(string name, EnumSource source)
    {
        var named = source.Values.Where(value => !IsReserved(value.Name)).Select(value => (Name: ZWaveNames.ToPascalCase(value.Name), value.Value, Summary: value.Name)).ToList();
        var duplicates = named.GroupBy(value => value.Name).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var members = named
            .Select(value => new EnumMemberPlan(duplicates.Contains(value.Name) ? value.Name + value.Value : value.Name, value.Value, value.Summary))
            .ToList();
        if (members.Select(member => member.Name).Distinct(StringComparer.Ordinal).Count() != members.Count)
        {
            throw new InvalidDataException($"The enum {name} has duplicate member names.");
        }

        return new EnumPlan(name, $"The values of {source.FieldXmlName}.", members);
    }

    private static bool HasNamedValue(IEnumerable<string> values) => values.Any(value => !IsReserved(value));

    private static bool IsReserved(string xmlName) => ZWaveNames.IsReserved(ZWaveNames.ToPascalCase(xmlName));
}
