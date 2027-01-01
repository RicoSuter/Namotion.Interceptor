using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// Removes the order of the children from the metadata of a folder or of the root of a storage that the tools return and
/// compare, so that the tools name no hidden child.
/// </summary>
internal sealed class OrderRemovingTransformation : IMcpValueTransformation
{
    private OrderRemovingTransformation()
    {
    }

    /// <summary>Gets the instance.</summary>
    public static OrderRemovingTransformation Instance { get; } = new();

    /// <inheritdoc />
    public object? Transform(RegisteredSubjectProperty member, object? value)
    {
        if (member.IsAttribute || member.Parent.Subject is not IMetadataContainer || !member.IsMetadata())
        {
            return value;
        }

        return value is ImmutableDictionary<string, JsonElement> metadata && metadata.ContainsKey(MetadataKeys.Order)
            ? metadata.Remove(MetadataKeys.Order)
            : value;
    }
}
