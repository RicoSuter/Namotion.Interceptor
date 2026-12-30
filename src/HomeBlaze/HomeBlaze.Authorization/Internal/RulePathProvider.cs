using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// The path provider that rule paths are matched with: the paths of <see cref="StateAttributePathProvider"/>, and a path
/// for every [State] property, attribute and metadata member, whatever its value.
/// </summary>
internal sealed class RulePathProvider : StateAttributePathProvider
{
    // Exact for the registration's lifetime: its name, parent and attribute metadata are readonly, and a subject's
    // properties are only added, never removed or replaced.
    private static readonly ConditionalWeakTable<RegisteredSubjectProperty, string> AttributeNames = new();

    private RulePathProvider()
    {
    }

    /// <summary>Gets the single instance.</summary>
    public static RulePathProvider Instance { get; } = new();

    public override bool TryGetPropertySegment(RegisteredSubjectProperty property, [NotNullWhen(true)] out string? segment)
    {
        // Not asked of the base, which reads the value of metadata: a component would follow the value of all metadata that
        // is checked while it renders, and a remembered answer would depend on a value that no version counts.
        if (property.IsMetadata())
        {
            segment = property.IsAttribute ? GetAttributeName(property) : property.Name;
            return segment is not null;
        }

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
            // A value that does not publish its changes has no path in the tools, but a rule must still find it.
            segment = property.TryGetAttribute(KnownAttributes.State) is not null ? property.Name : null;
        }

        return segment is not null;
    }

    // Property@Attribute, nested for an attribute of an attribute, as the tools show it under its property: an attribute
    // declared in C# has a property name of its own, such as Temperature_Unit, that no tool shows. Null when the chain of
    // properties is broken, as the registry tolerates.
    private static string? GetAttributeName(RegisteredSubjectProperty attribute)
    {
        if (AttributeNames.TryGetValue(attribute, out var cachedName))
        {
            return cachedName;
        }

        var name = BuildAttributeName(attribute);
        if (name is not null)
        {
            // A null is not stored: the missing property of the chain can still be added.
            AttributeNames.TryAdd(attribute, name);
        }

        return name;
    }

    private static string? BuildAttributeName(RegisteredSubjectProperty attribute)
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
