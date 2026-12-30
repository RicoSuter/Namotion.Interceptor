using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Abstractions;

/// <summary>
/// Resolves properties from paths.
/// </summary>
public static class SubjectPathResolverPropertyExtensions
{
    /// <summary>
    /// Resolves a property from a path: the part up to the last '/' resolves the subject as
    /// <see cref="ISubjectPathResolver.ResolveSubject"/> does, the rest names the property.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The path, such as <c>/Demo/Conveyor/Temperature</c> or <c>Motor/Speed</c>.</param>
    /// <param name="style">The style of the path.</param>
    /// <param name="relativeTo">The subject a relative path starts at, or null for the root.</param>
    /// <returns>The property, or null when the path leads to none.</returns>
    /// <remarks>
    /// Every property is found, also a secret one. Check <see cref="Metadata.ConfigurationMetadata.IsSecret"/> before the
    /// value is shown or passed on.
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
        var propertyName = path[(lastSlash + 1)..];
        if (propertyName.Length == 0)
        {
            return null;
        }

        var subject = lastSlash switch
        {
            < 0 => relativeTo ?? resolver.ResolveSubject("/", style),
            0 => resolver.ResolveSubject("/", style),
            _ => resolver.ResolveSubject(path[..lastSlash], style, relativeTo)
        };
        return subject?.TryGetRegisteredProperty(propertyName);
    }
}
