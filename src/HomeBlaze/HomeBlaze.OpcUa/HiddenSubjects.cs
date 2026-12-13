using System.Collections.Concurrent;
using HomeBlaze.Abstractions.Security;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.OpcUa;

/// <summary>
/// Tells which properties the OPC UA server never exposes because of <see cref="IHiddenFromConnectors"/>.
/// </summary>
internal static class HiddenSubjects
{
    private static readonly ConcurrentDictionary<Type, bool> HoldsHiddenSubjectsCache = new();

    /// <summary>
    /// Gets whether the property is a member of an <see cref="IHiddenFromConnectors"/> subject, or holds subjects and its
    /// declared type holds such subjects.
    /// </summary>
    public static bool IsHidden(RegisteredSubjectProperty property) =>
        property.Parent.Subject is IHiddenFromConnectors ||
        (property.CanContainSubjects && HoldsHiddenSubjects(property.Type));

    // Decided by the declared type, not the current value, so the answer never changes while the server runs; a subject
    // held through a broader type, such as a storage folder's children, shows up as an object without members.
    private static bool HoldsHiddenSubjects(Type type) =>
        HoldsHiddenSubjectsCache.GetOrAdd(type, static type =>
        {
            if (typeof(IHiddenFromConnectors).IsAssignableFrom(type))
            {
                return true;
            }

            if (type.IsArray)
            {
                return typeof(IHiddenFromConnectors).IsAssignableFrom(type.GetElementType());
            }

            return type.IsGenericType &&
                Array.Exists(type.GetGenericArguments(), typeof(IHiddenFromConnectors).IsAssignableFrom);
        });
}
