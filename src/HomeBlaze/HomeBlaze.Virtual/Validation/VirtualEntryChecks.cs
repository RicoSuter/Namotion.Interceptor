using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;

namespace HomeBlaze.Virtual.Validation;

/// <summary>The rules for one entry with a valid name, not for the entries below it.</summary>
internal static class VirtualEntryChecks
{
    /// <summary>
    /// Checks one entry; null when it is valid, otherwise the message of the
    /// issue.
    /// </summary>
    public static string? Check(string name, VirtualProperty property, VirtualEntryRules rules, VirtualEntryPlace place)
    {
        // The generated properties of a subject type list every property it declares, so a new one is reserved too.
        if (place == VirtualEntryPlace.Root && rules.ReservedNames.Contains(name))
        {
            return $"The name {name} is taken by a property of the {rules.SubjectName}.";
        }

        if (place == VirtualEntryPlace.Nested && VirtualNode.DefaultProperties.ContainsKey(name))
        {
            return $"The name {name} is taken by a property of the nested subject.";
        }

        object?[] sources = [property.Expression, property.Path, property.Integral, property.Properties];
        if (sources.Count(source => source is not null) != 1)
        {
            return "An entry has exactly one of expression, path, integral or properties.";
        }

        if (property.Properties is not null)
        {
            return CheckNestedEntry(property, place);
        }

        return (property.Integral is null ? null : CheckIntegralEntry(property, place)) ?? CheckValueEntry(property);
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

    private static string? CheckIntegralEntry(VirtualProperty property, VirtualEntryPlace place)
    {
        if (place == VirtualEntryPlace.Attribute)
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

        if ((property.Expression ?? property.Integral) is not { } text)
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
