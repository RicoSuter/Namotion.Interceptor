using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Abstractions;

/// <summary>
/// Resolves properties and their values from paths.
/// </summary>
/// <remarks>
/// For a subject that reads for itself: there is no viewer, so no permission is checked. What a person is shown is resolved
/// with their permissions, by the methods of the same names in <c>HomeBlaze.Services</c>.
/// </remarks>
public static class SubjectPathResolverPropertyExtensions
{
    /// <summary>
    /// Resolves a property from a path: the part up to the last '/' resolves the subject as
    /// <see cref="ISubjectPathResolver.ResolveSubject"/> does, the rest names the property.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The path, such as <c>/Demo/Conveyor/Temperature</c> or <c>Motor/Speed</c>. A property of
    /// <paramref name="relativeTo"/> itself is written without a prefix, as <c>Speed</c>; <c>./Speed</c> leads to none.</param>
    /// <param name="style">The style of the path.</param>
    /// <param name="relativeTo">The subject a relative path starts at, or null for the root.</param>
    /// <returns>The property, or null when the path leads to none.</returns>
    /// <remarks>
    /// Every property is found, also one that is secret or holds secrets. Use <see cref="ResolveReadableProperty"/> to
    /// read or show its value.
    /// </remarks>
    public static RegisteredSubjectProperty? ResolveProperty(
        this ISubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject? relativeTo = null)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var lastSlash = path.LastIndexOf('/');
        if (lastSlash == path.Length - 1)
        {
            return null;
        }

        var subject = lastSlash switch
        {
            < 0 => relativeTo ?? resolver.ResolveSubject("/", style),
            0 => resolver.ResolveSubject("/", style),
            _ => resolver.ResolveSubject(path[..lastSlash], style, relativeTo)
        };
        return subject?.TryGetRegisteredProperty(path[(lastSlash + 1)..]);
    }

    /// <summary>
    /// Resolves a property as <see cref="ResolveProperty"/> does when its value may be read and shown, see
    /// <see cref="PropertyMetadataExtensions.IsReadable"/>.
    /// </summary>
    /// <returns>The property, or null when the path leads to none or its value may not be read.</returns>
    /// <remarks>
    /// The remarks of <see cref="PropertyMetadataExtensions.IsReadable"/> apply: the value may have no change
    /// notifications, and it can hold secret members.
    /// </remarks>
    public static RegisteredSubjectProperty? ResolveReadableProperty(
        this ISubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject? relativeTo = null) =>
        resolver.ResolveProperty(path, style, relativeTo) is { } property && property.IsReadable() ? property : null;

    /// <summary>
    /// Resolves the value of the property that <see cref="ResolveProperty"/> finds for the path.
    /// </summary>
    /// <returns>The value, or null when the path leads to no property or the property is not
    /// <see cref="PropertyMetadataExtensions.IsExpressionReadable"/>, such as a secret configuration property.</returns>
    public static object? ResolveValue(
        this ISubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject? relativeTo = null) =>
        resolver.ResolveProperty(path, style, relativeTo) is { } property && property.IsExpressionReadable() ? property.GetValue() : null;
}
