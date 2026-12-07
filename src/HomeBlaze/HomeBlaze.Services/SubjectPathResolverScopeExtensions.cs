using HomeBlaze.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Services;

/// <summary>
/// Path resolution that starts at the nearest <see cref="IPathScope"/> of a subject.
/// </summary>
public static class SubjectPathResolverScopeExtensions
{
    /// <summary>
    /// Resolves a subject from a path. A relative path resolves from the scope of
    /// <paramref name="from"/>, and its first segment can be a name the scope knows.
    /// Without a scope this is <c>ResolveSubject</c> relative to <paramref name="from"/>.
    /// </summary>
    public static IInterceptorSubject? ResolveScopedSubject(
        this SubjectPathResolver resolver,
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
    /// Gets the absolute path that a path spells from <paramref name="from"/> as <see cref="ResolveScopedSubject"/>
    /// resolves it: the path itself when it is absolute, else the path of the subject it starts at, after its parent
    /// steps or at the name the scope knows, followed by its remaining segments. Null when that subject has no path or
    /// one of its parent steps is ambiguous.
    /// </summary>
    public static string? GetScopedAbsolutePath(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from)
    {
        if (path.StartsWith('/'))
        {
            return path;
        }

        var scope = from.TryGetFirstParentOrSelf<IPathScope>();
        var start = scope as IInterceptorSubject ?? from;
        var remaining = path;
        if (remaining.StartsWith("./", StringComparison.Ordinal))
        {
            remaining = remaining[2..];
        }
        else if (remaining.StartsWith("../", StringComparison.Ordinal) || remaining == "..")
        {
            while (remaining.StartsWith("../", StringComparison.Ordinal) || remaining == "..")
            {
                remaining = remaining[(remaining.StartsWith("../", StringComparison.Ordinal) ? 3 : 2)..];
                if (start.TryGetRegisteredSubject()?.Parents is not [var parent])
                {
                    return null;
                }

                start = parent.Property.Subject;
            }
        }
        else if (scope is not null && remaining.Length > 0)
        {
            var separator = remaining.IndexOf('/');
            if (scope.TryGetNamedSubject(separator < 0 ? remaining : remaining[..separator]) is { } named)
            {
                start = named;
                remaining = separator < 0 ? string.Empty : remaining[(separator + 1)..];
            }
        }

        var startPath = resolver.GetPath(start, style);
        return startPath is null || remaining.Length == 0
            ? startPath
            : string.Concat(startPath.TrimEnd('/'), "/", remaining);
    }

    /// <summary>
    /// Resolves the property a path ends at. The last segment of the path is the property name,
    /// and the part before it is resolved by <see cref="ResolveScopedSubject"/>.
    /// </summary>
    public static RegisteredSubjectProperty? ResolveScopedProperty(
        this SubjectPathResolver resolver,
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
    /// <see cref="SubjectRegistryExtensions.IsDisplayable"/>, such as a secret configuration property, resolves to null,
    /// as if it did not exist.
    /// </summary>
    public static RegisteredSubjectProperty? ResolveScopedDisplayableProperty(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from)
    {
        return resolver.ResolveScopedProperty(path, style, from).AsDisplayable();
    }

    /// <summary>
    /// Resolves the value for display of the property that <see cref="ResolveScopedDisplayableProperty"/> finds for the
    /// path, so the value of a property that is not displayable is never returned.
    /// </summary>
    public static object? ResolveScopedValue(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from) =>
        resolver.ResolveScopedDisplayableProperty(path, style, from)?.GetValue();
}
