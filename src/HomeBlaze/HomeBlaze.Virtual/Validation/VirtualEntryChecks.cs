using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;

namespace HomeBlaze.Virtual.Validation;

/// <summary>The rules for one entry with a valid name, not for the entries below it.</summary>
internal static class VirtualEntryChecks
{
    private const string KindMessage = "An entry has exactly one of expression, path, integral, json or properties.";
    private const string ItemMessage = "An item entry is a JSON entry without a source or an expression.";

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

        if (CheckList(property, rules, place) is { } listMessage)
        {
            return listMessage == string.Empty ? null : listMessage;
        }

        if (CheckKind(property, rules, place) is { } kindMessage)
        {
            return kindMessage;
        }

        if (property.Properties is not null)
        {
            return CheckNestedEntry(property, place);
        }

        return (property.Integral is null ? null : CheckIntegralEntry(property, place)) ?? CheckValueEntry(property);
    }

    private static string? CheckName(string name, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        // The generated properties of a subject type list every property it declares, so a new one is reserved too.
        if (place == VirtualEntryPlace.Root && rules.ReservedNames.Contains(name))
        {
            return $"The name {name} is taken by a property of the {rules.SubjectName}.";
        }

        return place is VirtualEntryPlace.Nested or VirtualEntryPlace.Item && VirtualNode.DefaultProperties.ContainsKey(name)
            ? $"The name {name} is taken by a property of the nested subject."
            : null;
    }

    // Null when the entry is no list and has nothing against the list and item rules; an empty text when it is a valid list.
    private static string? CheckList(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (property.Items is null)
        {
            return CheckNoList(property, place);
        }

        if (rules.SourceNames is null)
        {
            return $"A {rules.SubjectName} cannot have lists; use an HTTP subject.";
        }

        if (IsAttribute(place))
        {
            return "An attribute cannot be a list.";
        }

        if (place == VirtualEntryPlace.Item)
        {
            return ItemMessage;
        }

        if (property.Json is null)
        {
            return "A list needs a json query.";
        }

        if (property.DataType is not null || property.State is not null || property.Attributes is not null)
        {
            return "A list has no data type, state or attributes.";
        }

        return CheckListQueries(property, rules, place);
    }

    private static string? CheckListQueries(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (CheckKind(property, rules, place) is { } kindMessage)
        {
            return kindMessage;
        }

        if (!JsonQuery.TryParse(property.Json!, out _, out var queryError))
        {
            return queryError;
        }

        if (string.IsNullOrWhiteSpace(property.Key))
        {
            return "A list needs a key.";
        }

        if (!JsonQuery.TryParse(property.Key, out _, out var keyError))
        {
            return "Key: " + keyError;
        }

        return property.Items!.Count == 0 ? "A list needs at least one item entry." : string.Empty;
    }

    private static string? CheckNoList(VirtualProperty property, VirtualEntryPlace place)
    {
        if (property.Key is not null)
        {
            return "Only a list has a key.";
        }

        if (place is VirtualEntryPlace.Item or VirtualEntryPlace.ItemAttribute)
        {
            if (property.Source is not null)
            {
                return "An item entry has no source, as it queries the item.";
            }

            if (property.Path is not null || property.Integral is not null || property.Properties is not null)
            {
                return ItemMessage;
            }
        }

        return null;
    }

    private static bool IsAttribute(VirtualEntryPlace place) => place is VirtualEntryPlace.Attribute or VirtualEntryPlace.ItemAttribute;

    private static string? CheckKind(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        object?[] sources = [property.Expression, property.Path, property.Integral, property.Json, property.Properties];
        if (sources.Count(source => source is not null) != 1)
        {
            return KindMessage;
        }

        if (property.Source is not null && property.Json is null)
        {
            return "Only a JSON entry has a source.";
        }

        if (property.Json is not null && CheckJsonEntry(property, rules, place) is { } jsonMessage)
        {
            return jsonMessage;
        }

        return null;
    }

    private static string? CheckJsonEntry(VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        if (rules.SourceNames is not { } sourceNames)
        {
            return $"A {rules.SubjectName} cannot read JSON; use an HTTP subject.";
        }

        if (IsAttribute(place))
        {
            return "An attribute cannot be a JSON entry.";
        }

        if (place == VirtualEntryPlace.Item)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(property.Source))
        {
            return "A JSON entry needs a source.";
        }

        return sourceNames.Contains(property.Source) ? null : $"There is no source named {property.Source}.";
    }

    private static string? CheckNestedEntry(VirtualProperty property, VirtualEntryPlace place)
    {
        if (IsAttribute(place))
        {
            return "An attribute cannot hold properties.";
        }

        return property.DataType is null && property.State is null && property.Attributes is null
            ? null
            : "A nested subject has no data type, state or attributes.";
    }

    private static string? CheckIntegralEntry(VirtualProperty property, VirtualEntryPlace place)
    {
        if (IsAttribute(place))
        {
            return "An attribute cannot be an integral.";
        }

        if (property.DataType != VirtualDataType.Number)
        {
            return "An integral needs the data type Number.";
        }

        if (property.State is null)
        {
            return "An integral needs state, as it continues from its recorded history.";
        }

        return property.Attributes?.ContainsKey(VirtualPropertyMaterializer.IntegralSourceName) == true
            ? $"The attribute name {VirtualPropertyMaterializer.IntegralSourceName} is taken by the integral."
            : null;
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
            return JsonQuery.TryParse(query, out _, out var error) ? null : error;
        }

        return CheckExpression(property.Expression ?? property.Integral);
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
