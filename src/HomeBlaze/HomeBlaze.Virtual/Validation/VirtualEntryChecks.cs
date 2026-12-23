using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;

namespace HomeBlaze.Virtual.Validation;

/// <summary>The rules for one entry with a valid name, not for the entries below it.</summary>
internal static class VirtualEntryChecks
{
    private const string KindMessage = "An entry has exactly one of expression, path, json or properties.";

    /// <summary>
    /// Checks one entry; null when it is valid, otherwise the message of the issue. The entry is null when the
    /// configuration has a null instead of an object.
    /// </summary>
    public static string? Check(string name, VirtualProperty? property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (CheckName(name, rules, place) is { } nameMessage)
        {
            return nameMessage;
        }

        if (property is null)
        {
            return KindMessage;
        }

        if (CheckKind(property, rules, place) is { } kindMessage)
        {
            return kindMessage;
        }

        return property.Properties is not null ? CheckNestedEntry(property, place) : CheckValueEntry(property);
    }

    private static string? CheckName(string name, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        // The generated properties of a subject type list every property it declares, so a new one is reserved too.
        if (place == VirtualEntryPlace.Root && rules.ReservedNames.Contains(name))
        {
            return $"The name {name} is taken by a property of the {rules.SubjectName}.";
        }

        return place == VirtualEntryPlace.Nested && VirtualNode.DefaultProperties.ContainsKey(name)
            ? $"The name {name} is taken by a property of the nested subject."
            : null;
    }

    private static string? CheckKind(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (CountSet(property.Expression) + CountSet(property.Path) + CountSet(property.Json) + CountSet(property.Properties) != 1)
        {
            return KindMessage;
        }

        if (property.Json is null)
        {
            if (property.Source is not null)
            {
                return "Only a JSON entry has a source.";
            }

            return property.Aggregate is not null ? "Only a JSON entry has an aggregate." : null;
        }

        return CheckJsonEntry(property, rules, place);
    }

    private static int CountSet(object? value) => value is null ? 0 : 1;

    private static string? CheckJsonEntry(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (rules.SourceNames is not { } sourceNames)
        {
            return $"A {rules.SubjectName} cannot read JSON; use an HTTP subject.";
        }

        if (place == VirtualEntryPlace.Attribute)
        {
            return "An attribute cannot be a JSON entry.";
        }

        if (string.IsNullOrWhiteSpace(property.Source))
        {
            return "A JSON entry needs a source.";
        }

        return sourceNames.Contains(property.Source) ? null : $"There is no source named {property.Source}.";
    }

    private static string? CheckNestedEntry(VirtualProperty property, VirtualEntryPlace place)
    {
        if (place == VirtualEntryPlace.Attribute)
        {
            return "An attribute cannot hold properties.";
        }

        return property.DataType is null && property.State is null && property.Attributes is null
            ? null
            : "A nested subject has no data type, state or attributes.";
    }

    private static string? CheckValueEntry(VirtualProperty property)
    {
        if (property.DataType is not { } dataType)
        {
            return "A data type is required.";
        }

        if (!Enum.IsDefined(dataType))
        {
            return "The data type is not known.";
        }

        if (property.Path is { } path && string.IsNullOrWhiteSpace(path))
        {
            return "A path is required.";
        }

        if (property.Json is { } query)
        {
            return CheckJsonQuery(query, property.Aggregate, dataType);
        }

        return CheckExpression(property.Expression);
    }

    private static string? CheckJsonQuery(string query, VirtualAggregate? aggregate, VirtualDataType dataType)
    {
        if (!JsonQuery.TryParse(query, aggregate, out _, out var error))
        {
            return error;
        }

        if (aggregate == VirtualAggregate.Count && dataType != VirtualDataType.Number)
        {
            return "The aggregate Count needs the data type Number.";
        }

        return aggregate is VirtualAggregate.Sum or VirtualAggregate.Minimum or VirtualAggregate.Maximum && dataType == VirtualDataType.DateTime
            ? $"The aggregate {aggregate} gives a number, so it cannot have the data type DateTime."
            : null;
    }

    private static string? CheckExpression(string? text)
    {
        if (text is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return "An expression is required.";
        }

        return VirtualExpression.TryParse(text, out _, out var error) ? null : error;
    }
}
