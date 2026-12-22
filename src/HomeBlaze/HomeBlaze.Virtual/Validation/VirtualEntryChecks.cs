using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using EntryIssue = (HomeBlaze.Virtual.Validation.VirtualIssueField Field, string Message);

namespace HomeBlaze.Virtual.Validation;

/// <summary>The rules for one entry with a valid name, not for the entries below it.</summary>
internal static class VirtualEntryChecks
{
    private const string KindMessage = "An entry has exactly one of expression, path, json or properties.";
    private const string ItemMessage = "An item entry is a JSON entry without a source or an expression.";

    /// <summary>
    /// Checks one entry; null when it is valid, otherwise the field and the message of the issue. The entry is null when
    /// the configuration has a null instead of an object.
    /// </summary>
    public static EntryIssue? Check(string name, VirtualProperty? property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (CheckName(name, rules, place) is { } nameIssue)
        {
            return nameIssue;
        }

        if (property is null)
        {
            return (VirtualIssueField.Kind, KindMessage);
        }

        if (property.Items is not null)
        {
            return CheckDictionary(property, rules, place);
        }

        if (CheckNoDictionary(property, place) is { } noDictionaryIssue)
        {
            return noDictionaryIssue;
        }

        if (CheckKind(property, rules, place) is { } kindIssue)
        {
            return kindIssue;
        }

        return property.Properties is not null ? CheckNestedEntry(property, place) : CheckValueEntry(property);
    }

    /// <summary>Whether an entry at the place is an attribute, of a property or of an item entry.</summary>
    public static bool IsAttribute(VirtualEntryPlace place) => place is VirtualEntryPlace.Attribute or VirtualEntryPlace.ItemAttribute;

    private static EntryIssue? CheckName(string name, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        // The generated properties of a subject type list every property it declares, so a new one is reserved too.
        if (place == VirtualEntryPlace.Root && rules.ReservedNames.Contains(name))
        {
            return (VirtualIssueField.Name, $"The name {name} is taken by a property of the {rules.SubjectName}.");
        }

        return place is VirtualEntryPlace.Nested or VirtualEntryPlace.Item && VirtualNode.DefaultProperties.ContainsKey(name)
            ? (VirtualIssueField.Name, $"The name {name} is taken by a property of the nested subject.")
            : null;
    }

    // The message of the issue of a dictionary; null when it is valid.
    private static EntryIssue? CheckDictionary(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (rules.SourceNames is null)
        {
            return (VirtualIssueField.Kind, $"A {rules.SubjectName} cannot have dictionaries; use an HTTP subject.");
        }

        if (IsAttribute(place))
        {
            return (VirtualIssueField.Kind, "An attribute cannot be a dictionary.");
        }

        if (place == VirtualEntryPlace.Item)
        {
            return (VirtualIssueField.Kind, ItemMessage);
        }

        if (property.Json is null)
        {
            return (VirtualIssueField.Value, "A dictionary needs a json query.");
        }

        if (property.DataType is not null || property.State is not null || property.Attributes is not null)
        {
            return (VirtualIssueField.Entry, "A dictionary has no data type, state or attributes.");
        }

        return CheckDictionaryQueries(property, rules, place);
    }

    private static EntryIssue? CheckDictionaryQueries(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (CheckKind(property, rules, place) is { } kindIssue)
        {
            return kindIssue;
        }

        if (property.Aggregate is not null)
        {
            return (VirtualIssueField.Aggregate, "A dictionary has no aggregate.");
        }

        if (string.IsNullOrWhiteSpace(property.Key))
        {
            return (VirtualIssueField.Key, "A dictionary needs a key.");
        }

        if (!JsonDictionaryRead.TryParseItemsQuery(property.Json!, out _, out var queryError))
        {
            return (VirtualIssueField.Value, queryError);
        }

        if (!JsonDictionaryRead.TryParseKey(property.Key, out _, out var keyError))
        {
            return (VirtualIssueField.Key, keyError);
        }

        return property.Items!.Count == 0 ? (VirtualIssueField.Entry, "A dictionary needs at least one item entry.") : null;
    }

    private static EntryIssue? CheckNoDictionary(VirtualProperty property, VirtualEntryPlace place)
    {
        if (property.Key is not null)
        {
            return (VirtualIssueField.Key, "Only a dictionary has a key.");
        }

        if (place is not (VirtualEntryPlace.Item or VirtualEntryPlace.ItemAttribute))
        {
            return null;
        }

        if (property.Source is not null)
        {
            return (VirtualIssueField.Source, "An item entry has no source, as it queries the item.");
        }

        return property.Path is not null || property.Properties is not null ? (VirtualIssueField.Kind, ItemMessage) : null;
    }

    private static EntryIssue? CheckKind(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (CountSet(property.Expression) + CountSet(property.Path) + CountSet(property.Json) + CountSet(property.Properties) != 1)
        {
            return (VirtualIssueField.Kind, KindMessage);
        }

        if (property.Json is null)
        {
            if (property.Source is not null)
            {
                return (VirtualIssueField.Source, "Only a JSON entry has a source.");
            }

            return property.Aggregate is not null ? (VirtualIssueField.Aggregate, "Only a JSON entry has an aggregate.") : null;
        }

        return CheckJsonEntry(property, rules, place);
    }

    private static int CountSet(object? value) => value is null ? 0 : 1;

    private static EntryIssue? CheckJsonEntry(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (rules.SourceNames is not { } sourceNames)
        {
            return (VirtualIssueField.Kind, $"A {rules.SubjectName} cannot read JSON; use an HTTP subject.");
        }

        if (IsAttribute(place))
        {
            return (VirtualIssueField.Kind, "An attribute cannot be a JSON entry.");
        }

        // An item entry queries the item, not the answer of a source.
        if (place == VirtualEntryPlace.Item)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(property.Source))
        {
            return (VirtualIssueField.Source, "A JSON entry needs a source.");
        }

        return sourceNames.Contains(property.Source) ? null : (VirtualIssueField.Source, $"There is no source named {property.Source}.");
    }

    private static EntryIssue? CheckNestedEntry(VirtualProperty property, VirtualEntryPlace place)
    {
        if (IsAttribute(place))
        {
            return (VirtualIssueField.Kind, "An attribute cannot hold properties.");
        }

        return property.DataType is null && property.State is null && property.Attributes is null
            ? null
            : (VirtualIssueField.Entry, "A nested subject has no data type, state or attributes.");
    }

    private static EntryIssue? CheckValueEntry(VirtualProperty property)
    {
        if (property.DataType is not { } dataType)
        {
            return (VirtualIssueField.DataType, "A data type is required.");
        }

        if (!Enum.IsDefined(dataType))
        {
            return (VirtualIssueField.DataType, "The data type is not known.");
        }

        if (property.Path is { } path && string.IsNullOrWhiteSpace(path))
        {
            return (VirtualIssueField.Value, "A path is required.");
        }

        if (property.Json is { } query)
        {
            return CheckJsonQuery(query, property.Aggregate, dataType);
        }

        return CheckExpression(property.Expression);
    }

    private static EntryIssue? CheckJsonQuery(string query, VirtualAggregate? aggregate, VirtualDataType dataType)
    {
        if (!JsonQuery.TryParse(query, aggregate, out _, out var error))
        {
            return (VirtualIssueField.Value, error);
        }

        if (aggregate == VirtualAggregate.Count && dataType != VirtualDataType.Number)
        {
            return (VirtualIssueField.Aggregate, "The aggregate Count needs the data type Number.");
        }

        return aggregate is VirtualAggregate.Sum or VirtualAggregate.Min or VirtualAggregate.Max && dataType == VirtualDataType.DateTime
            ? (VirtualIssueField.Aggregate, $"The aggregate {aggregate} gives a number, so it cannot have the data type DateTime.")
            : null;
    }

    private static EntryIssue? CheckExpression(string? text)
    {
        if (text is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return (VirtualIssueField.Value, "An expression is required.");
        }

        return VirtualExpression.TryParse(text, out _, out var error) ? null : (VirtualIssueField.Value, error);
    }
}
