using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services.Display;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization;

/// <summary>
/// The paths the tools show the graph with: [State] properties, properties that hold subjects, and metadata where it has
/// a value (<c>HomeBlaze:Metadata</c> of a subject, <c>Temperature@HomeBlaze:Metadata</c> of a property); segments are
/// separated by <c>/</c>.
/// </summary>
public class StateAttributePathProvider : PathProviderBase
{
    public override char PathSeparator => ExpressionDisplay.PathSeparator;

    public override bool TryGetPropertySegment(RegisteredSubjectProperty property, [NotNullWhen(true)] out string? segment)
    {
        // Nothing outside of a page can follow such a value, and its type object would let it pass as one that holds a subject.
        if (property.TryGetStateMetadata() is { PublishesChanges: false })
        {
            segment = null;
            return false;
        }

        segment = property.TryGetAttribute(KnownAttributes.State) is not null || property.CanContainSubjects || IsMetadataWithValue(property)
            ? property.Name
            : null;
        return segment is not null;
    }

    // Removed metadata stays as a null value, as the registry cannot remove a property; it is listed as no metadata.
    private static bool IsMetadataWithValue(RegisteredSubjectProperty property) => property.IsMetadata() && property.GetValue() is not null;
}
