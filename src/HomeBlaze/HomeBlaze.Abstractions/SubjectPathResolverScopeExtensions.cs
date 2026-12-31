using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Abstractions;

/// <summary>
/// Path resolution that starts at the nearest <see cref="IPathScope"/> of a subject.
/// </summary>
/// <remarks>
/// For a subject that reads for itself: there is no viewer, so no permission is checked. What a person is shown is resolved
/// with their permissions, by the methods of the same names in <c>HomeBlaze.Services</c>.
/// </remarks>
public static class SubjectPathResolverScopeExtensions
{
    /// <summary>
    /// Resolves a subject from a path. A relative path resolves from the scope of
    /// <paramref name="from"/>, and its first segment can be a name the scope knows.
    /// Without a scope this is <c>ResolveSubject</c> relative to <paramref name="from"/>.
    /// </summary>
    public static IInterceptorSubject? ResolveScopedSubject(
        this ISubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from)
    {
        var scope = from.TryGetFirstParentOrSelf<IPathScope>();
        if (scope is not IInterceptorSubject scopeSubject)
        {
            return resolver.ResolveSubject(path, style, from);
        }

        if (string.IsNullOrEmpty(path))
        {
            return scopeSubject;
        }

        var hasPrefix = path.StartsWith('/')
            || path.StartsWith("./", StringComparison.Ordinal)
            || path.StartsWith("../", StringComparison.Ordinal)
            || path == "..";
        if (hasPrefix)
        {
            return resolver.ResolveSubject(path, style, scopeSubject);
        }

        var separator = path.IndexOf('/');
        var named = scope.TryGetNamedSubject(separator < 0 ? path : path[..separator]);
        if (named is null)
        {
            return resolver.ResolveSubject(path, style, scopeSubject);
        }

        return separator < 0 ? named : resolver.ResolveSubject("./" + path[(separator + 1)..], style, named);
    }

    /// <summary>
    /// Resolves the property a path ends at. The last segment of the path is the property name,
    /// and the part before it is resolved by <see cref="ResolveScopedSubject"/>.
    /// </summary>
    public static RegisteredSubjectProperty? ResolveScopedProperty(
        this ISubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var lastSlash = path.LastIndexOf('/');
        if (lastSlash < 0)
        {
            var scopeSubject = from.TryGetFirstParentOrSelf<IPathScope>() as IInterceptorSubject ?? from;
            return scopeSubject.TryGetRegisteredProperty(path);
        }

        var propertyName = path[(lastSlash + 1)..];
        if (propertyName.Length == 0)
        {
            return null;
        }

        var subject = resolver.ResolveScopedSubject(lastSlash == 0 ? "/" : path[..lastSlash], style, from);
        return subject?.TryGetRegisteredProperty(propertyName);
    }

    /// <summary>
    /// Resolves a property for showing its value, for example in a page expression or a value widget: the same as
    /// <see cref="ResolveScopedProperty"/>, except that a property that is not
    /// <see cref="PropertyMetadataExtensions.IsReadable"/>, such as a secret configuration property, resolves to null,
    /// as if it did not exist.
    /// </summary>
    /// <remarks>Only for a render. A subject that reads a value for itself uses <see cref="ResolveScopedValue"/>.</remarks>
    public static RegisteredSubjectProperty? ResolveScopedReadableProperty(
        this ISubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from)
    {
        return resolver.ResolveScopedProperty(path, style, from) is { } property && property.IsReadable() ? property : null;
    }

    /// <summary>
    /// Resolves the value of the property that <see cref="ResolveScopedProperty"/> finds for the path, for a subject that takes
    /// the path from its configuration. A property that is not <see cref="PropertyMetadataExtensions.IsExpressionReadable"/> gives null.
    /// </summary>
    public static object? ResolveScopedValue(
        this ISubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from) =>
        resolver.ResolveScopedProperty(path, style, from) is { } property && property.IsExpressionReadable() ? property.GetValue() : null;
}
