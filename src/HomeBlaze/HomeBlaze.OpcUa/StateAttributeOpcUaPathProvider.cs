using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.OpcUa;

public class StateAttributeOpcUaPathProvider : PathProviderBase
{
    public override bool TryGetPropertySegment(RegisteredSubjectProperty property, [NotNullWhen(true)] out string? segment)
    {
        // Nothing outside of a page can follow such a value, and its type object would let it pass as one that holds a subject.
        if (property.TryGetStateMetadata() is { PublishesChanges: false })
        {
            segment = null;
            return false;
        }

        segment = property.TryGetAttribute(KnownAttributes.State) is not null || property.CanContainSubjects ? property.Name : null;
        return segment is not null;
    }
}
