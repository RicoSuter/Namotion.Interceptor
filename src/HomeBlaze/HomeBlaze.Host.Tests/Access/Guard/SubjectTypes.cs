using System.Reflection;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>
/// The types whose members are members of subjects: the subject classes, and the interfaces of the assemblies that one of
/// their subject classes implements, such as <c>IPowerMeter</c>. The interfaces of the interceptor library itself are no
/// members of a subject.
/// </summary>
internal sealed class SubjectTypes(IEnumerable<Assembly> assemblies)
{
    private readonly HashSet<Type> _interfaces = GetInterfaces(assemblies.ToHashSet());

    /// <summary>Gets whether the members of the type are members of a subject.</summary>
    public bool Contains(Type type) =>
        type.IsInterface ? _interfaces.Contains(GetDefinition(type)) : type.IsAssignableTo(typeof(IInterceptorSubject));

    /// <summary>
    /// Gets whether the type is a subject, or holds subjects, such as an array, a collection, a dictionary or a tuple of
    /// subjects.
    /// </summary>
    public bool ContainsAny(Type type) =>
        Contains(type) ||
        (type.GetElementType() is { } elementType && ContainsAny(elementType)) ||
        type.GetGenericArguments().Any(ContainsAny);

    /// <summary>Gets the definition of a generic type, else the type.</summary>
    public static Type GetDefinition(Type type) =>
        type is { IsGenericType: true, IsGenericTypeDefinition: false } ? type.GetGenericTypeDefinition() : type;

    private static HashSet<Type> GetInterfaces(HashSet<Assembly> assemblies) => assemblies
        .SelectMany(assembly => assembly.GetTypes())
        .Where(type => type.IsClass && type.IsAssignableTo(typeof(IInterceptorSubject)))
        .SelectMany(type => type.GetInterfaces())
        .Select(GetDefinition)
        .Where(type => assemblies.Contains(type.Assembly) && !type.Assembly.GetName().Name!.StartsWith("Namotion.Interceptor", StringComparison.Ordinal))
        .ToHashSet();
}
