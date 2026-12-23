using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using EntryIssue = (HomeBlaze.Virtual.Validation.VirtualIssueField Field, string Message);

namespace HomeBlaze.Virtual.Validation;

/// <summary>
/// The rules for one entry with a valid name, not for the entries below it. Only the first issue of an entry is reported,
/// so the checks run in the order in which the editor shows the fields they are about, top to bottom, and a check reads
/// only its own field and the fields above it. An issue that appears while the user types in a field then shows at that
/// field or below it, never above, so the field being typed in does not move. An issue about the entry as a whole, or
/// about a field that the editor does not show for the entry, shows at the name, so its check runs first.
/// </summary>
internal static class VirtualEntryChecks
{
    private const string KindMessage = "An entry has exactly one of expression, path, integral, json or properties.";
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

    // The editor shows the source, the query and the key of a dictionary below its name; the other issues show at the name.
    private static EntryIssue? CheckDictionary(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (rules.SourceNames is not { } sourceNames)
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

        return CheckDictionaryEntry(property) ?? CheckSource(property.Source, sourceNames) ?? CheckDictionaryQueries(property.Json, property.Key);
    }

    private static EntryIssue? CheckDictionaryEntry(VirtualProperty property)
    {
        if (property.DataType is not null || property.State is not null || property.Attributes is not null)
        {
            return (VirtualIssueField.Entry, "A dictionary has no data type, state or attributes.");
        }

        if (property.Expression is not null || property.Path is not null || property.Integral is not null || property.Properties is not null)
        {
            return (VirtualIssueField.Kind, KindMessage);
        }

        if (property.Aggregate is not null)
        {
            return (VirtualIssueField.Aggregate, "A dictionary has no aggregate.");
        }

        return property.Items!.Count == 0 ? (VirtualIssueField.Entry, "A dictionary needs at least one item entry.") : null;
    }

    private static EntryIssue? CheckDictionaryQueries(string? query, string? key)
    {
        if (query is null)
        {
            return (VirtualIssueField.Value, "A dictionary needs a json query.");
        }

        if (!JsonDictionaryRead.TryParseItemsQuery(query, out _, out var queryError))
        {
            return (VirtualIssueField.Value, queryError);
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            return (VirtualIssueField.Key, "A dictionary needs a key.");
        }

        return JsonDictionaryRead.TryParseKey(key, out _, out var keyError) ? null : (VirtualIssueField.Key, keyError);
    }

    // The fields these are about are not shown for an entry that is not a dictionary, or for an item entry.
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

        return property.Path is not null || property.Integral is not null || property.Properties is not null
            ? (VirtualIssueField.Kind, ItemMessage)
            : null;
    }

    private static EntryIssue? CheckKind(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        // The source and the aggregate are shown only for a JSON entry, so these show at the name, above the kind.
        if (property.Json is null)
        {
            if (property.Source is not null)
            {
                return (VirtualIssueField.Source, "Only a JSON entry has a source.");
            }

            if (property.Aggregate is not null)
            {
                return (VirtualIssueField.Aggregate, "Only a JSON entry has an aggregate.");
            }
        }

        if (CountSet(property.Expression) + CountSet(property.Path) + CountSet(property.Integral) + CountSet(property.Json) + CountSet(property.Properties) != 1)
        {
            return (VirtualIssueField.Kind, KindMessage);
        }

        if (property.Integral is not null)
        {
            return CheckIntegralKind(rules, place);
        }

        return property.Json is null ? null : CheckJsonEntry(property, rules, place);
    }

    private static int CountSet(object? value) => value is null ? 0 : 1;

    // An integral continues from its recorded history, which an HTTP subject does not look up.
    private static EntryIssue? CheckIntegralKind(VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (rules.SourceNames is not null)
        {
            return (VirtualIssueField.Kind, "Only a virtual subject can have integrals.");
        }

        return IsAttribute(place) ? (VirtualIssueField.Kind, "An attribute cannot be an integral.") : null;
    }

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
        return place == VirtualEntryPlace.Item ? null : CheckSource(property.Source, sourceNames);
    }

    private static EntryIssue? CheckSource(string? source, IReadOnlyCollection<string> sourceNames)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return (VirtualIssueField.Source, "A JSON entry needs a source.");
        }

        return sourceNames.Contains(source) ? null : (VirtualIssueField.Source, $"There is no source named {source}.");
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

    // The editor shows the expression, path or query, then the aggregate, then the data type.
    private static EntryIssue? CheckValueEntry(VirtualProperty property)
    {
        if (CheckValue(property) is { } valueIssue)
        {
            return valueIssue;
        }

        if (property.DataType is not { } dataType)
        {
            return (VirtualIssueField.DataType, "A data type is required.");
        }

        if (!Enum.IsDefined(dataType))
        {
            return (VirtualIssueField.DataType, "The data type is not known.");
        }

        return property.Integral is not null ? CheckIntegralEntry(property, dataType) : CheckAggregateDataType(property.Aggregate, dataType);
    }

    // At the data type, the lower of the two fields, so that choosing an aggregate adds no issue above it.
    private static EntryIssue? CheckAggregateDataType(VirtualAggregate? aggregate, VirtualDataType dataType)
    {
        if (aggregate == VirtualAggregate.Count && dataType != VirtualDataType.Number)
        {
            return (VirtualIssueField.DataType, "The aggregate Count needs the data type Number.");
        }

        return aggregate is VirtualAggregate.Sum or VirtualAggregate.Minimum or VirtualAggregate.Maximum && dataType == VirtualDataType.DateTime
            ? (VirtualIssueField.DataType, $"The aggregate {aggregate} gives a number, so it cannot have the data type DateTime.")
            : null;
    }

    private static EntryIssue? CheckValue(VirtualProperty property)
    {
        if (property.Path is { } path)
        {
            return string.IsNullOrWhiteSpace(path) ? (VirtualIssueField.Value, "A path is required.") : null;
        }

        if (property.Json is not { } query)
        {
            return CheckExpression(property.Expression ?? property.Integral);
        }

        if (!JsonQuery.TryParse(query, aggregate: null, out var parsed, out var error))
        {
            return (VirtualIssueField.Value, error);
        }

        return JsonQuery.GetAggregateError(parsed.Path, property.Aggregate) is { } aggregateError ? (VirtualIssueField.Aggregate, aggregateError) : null;
    }

    private static EntryIssue? CheckIntegralEntry(VirtualProperty property, VirtualDataType dataType)
    {
        if (dataType != VirtualDataType.Number)
        {
            return (VirtualIssueField.DataType, "An integral needs the data type Number.");
        }

        if (property.State is null)
        {
            return (VirtualIssueField.Entry, "An integral needs state, as it continues from its recorded history.");
        }

        return property.Attributes?.ContainsKey(VirtualPropertyMaterializer.IntegralSourceName) == true
            ? (VirtualIssueField.Entry, $"The attribute name {VirtualPropertyMaterializer.IntegralSourceName} is taken by the integral.")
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
