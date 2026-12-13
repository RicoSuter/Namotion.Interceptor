using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions;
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
        var isExposed = !HiddenSubjects.IsHidden(property) &&
            (property.CanContainSubjects || property.TryGetAttribute(KnownAttributes.State) is not null);

        segment = isExposed ? property.Name : null;
        return isExposed;
    }
}
