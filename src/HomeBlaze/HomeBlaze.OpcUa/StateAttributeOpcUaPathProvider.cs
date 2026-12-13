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
        var isExposed = property.Parent.Subject is not IHiddenFromConnectors &&
            (property.CanContainSubjects
                ? !HoldsHiddenSubjects(property.Type)
                : property.TryGetAttribute(KnownAttributes.State) is not null);

        segment = isExposed ? property.Name : null;
        return isExposed;
    }

    // Decided by the declared type, not the current value, so the answer never changes while the server runs; a subject
    // held through a broader type, such as a storage folder's children, shows up as an object without members.
    private static bool HoldsHiddenSubjects(Type type)
    {
        if (typeof(IHiddenFromConnectors).IsAssignableFrom(type))
        {
            return true;
        }

        if (type.IsArray)
        {
            return typeof(IHiddenFromConnectors).IsAssignableFrom(type.GetElementType());
        }

        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                if (typeof(IHiddenFromConnectors).IsAssignableFrom(argument))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
