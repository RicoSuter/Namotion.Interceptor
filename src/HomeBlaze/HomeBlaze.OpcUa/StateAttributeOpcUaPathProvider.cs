using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Abstractions.Security;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.OpcUa;

/// <summary>
/// Exposes the [State] properties and the subject-holding properties of a subject. It exposes no member of an
/// <see cref="IHiddenFromConnectors"/> subject and no property whose declared type holds such subjects.
/// </summary>
public class StateAttributeOpcUaPathProvider : PathProviderBase
{
    public override bool TryGetPropertySegment(RegisteredSubjectProperty property, [NotNullWhen(true)] out string? segment)
    {
        // Nothing outside of a page can follow a value that does not publish its changes, and its type object would let it
        // pass as one that holds a subject.
        var isExposed = !HiddenSubjects.IsHidden(property) &&
            property.TryGetStateMetadata() is not { PublishesChanges: false } &&
            (property.CanContainSubjects || property.TryGetAttribute(KnownAttributes.State) is not null);

        segment = isExposed ? property.Name : null;
        return isExposed;
    }
}
