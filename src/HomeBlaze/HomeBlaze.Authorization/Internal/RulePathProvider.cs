using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// The path provider that rule paths are matched with: the paths of <see cref="StateAttributePathProvider"/>, and a path
/// for every attribute and metadata member, whatever its value.
/// </summary>
internal sealed class RulePathProvider : StateAttributePathProvider
{
    private RulePathProvider()
    {
    }

    /// <summary>Gets the single instance.</summary>
    public static RulePathProvider Instance { get; } = new();

    public override bool TryGetPropertySegment(RegisteredSubjectProperty property, [NotNullWhen(true)] out string? segment)
    {
        if (base.TryGetPropertySegment(property, out segment))
        {
            return true;
        }

        if (property.IsAttribute)
        {
            segment = GetAttributeName(property);
        }
        else
        {
            segment = property.IsMetadata() ? property.Name : null;
        }

        return segment is not null;
    }

    // Property@Attribute, nested for an attribute of an attribute, as the tools show it under its property: an attribute
    // declared in C# has a property name of its own, such as Temperature_Unit, that no tool shows. Null when the chain of
    // properties is broken, as the registry tolerates.
    private static string? GetAttributeName(RegisteredSubjectProperty attribute)
    {
        var name = attribute.BrowseName;
        var remainingSteps = attribute.Parent.Properties.Length;
        var current = attribute;
        while (current.IsAttribute)
        {
            var property = current.Parent.TryGetProperty(current.AttributeMetadata.PropertyName);
            if (property is null || --remainingSteps < 0)
            {
                return null;
            }

            name = string.Concat(property.IsAttribute ? property.BrowseName : property.Name, "@", name);
            current = property;
        }

        return name;
    }
}
