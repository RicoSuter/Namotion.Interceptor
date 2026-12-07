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
        if (path.StartsWith('/'))
        {
            return resolver.ResolveSubject(path, style, from);
        }

        if (GetScopedStart(path, from) is not { } start)
        {
            // ResolveSubject reads the paths version before it finds a parent step ambiguous, which a caller that
            // tracks its reads depends on to resolve again once the graph changes.
            _ = resolver.PathsVersion;
            return null;
        }

        return start.RemainingStart == path.Length && start.IsAnsweredByScope
            ? start.Subject
            : resolver.ResolveSubject(GetRelativePath(path, start.RemainingStart), style, start.Subject);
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

        if (GetScopedStart(path, from) is not { } start ||
            resolver.GetPath(start.Subject, style) is not { } startPath)
        {
            return null;
        }

        return start.RemainingStart == path.Length
            ? startPath
            : string.Concat(startPath.AsSpan().TrimEnd('/'), "/", path.AsSpan(start.RemainingStart));
    }

    // Where a relative path starts: at the scope of from, or at from without one; after "./" or the ".." steps over
    // single parents; or at the subject the scope knows by the first segment. Null after a parent step that is
    // ambiguous or leaves the registry.
    private static ScopedStart? GetScopedStart(string path, IInterceptorSubject from)
    {
        var scope = from.TryGetFirstParentOrSelf<IPathScope>();
        var start = scope as IInterceptorSubject ?? from;
        if (path.StartsWith("./", StringComparison.Ordinal))
        {
            return new ScopedStart(start, 2, IsAnsweredByScope: false);
        }

        if (IsParentStep(path, 0))
        {
            var index = 0;
            while (IsParentStep(path, index))
            {
                index += path.AsSpan(index).StartsWith("../") ? 3 : 2;
                if (start.TryGetRegisteredSubject()?.Parents is not [var parent])
                {
                    return null;
                }

                start = parent.Property.Subject;
            }

            return new ScopedStart(start, index, IsAnsweredByScope: false);
        }

        if (scope is null)
        {
            return new ScopedStart(start, 0, IsAnsweredByScope: false);
        }

        if (path.Length == 0)
        {
            return new ScopedStart(start, 0, IsAnsweredByScope: true);
        }

        var separator = path.IndexOf('/');
        return scope.TryGetNamedSubject(separator < 0 ? path : path[..separator]) is { } named
            ? new ScopedStart(named, separator < 0 ? path.Length : separator + 1, IsAnsweredByScope: true)
            : new ScopedStart(start, 0, IsAnsweredByScope: false);
    }

    private static bool IsParentStep(string path, int index)
    {
        var rest = path.AsSpan(index);
        return rest.StartsWith("../") || rest.SequenceEqual("..");
    }

    // The rest of the path after its start, spelled so that ResolveSubject resolves it from the start whatever it
    // begins with.
    private static string GetRelativePath(string path, int remainingStart)
    {
        if (remainingStart == 0 || remainingStart == path.Length)
        {
            return path[remainingStart..];
        }

        return path.AsSpan(0, remainingStart).EndsWith("./")
            ? path[(remainingStart - 2)..]
            : string.Concat("./", path.AsSpan(remainingStart));
    }

    // The subject a relative path starts at, the index where the segments after it begin, and whether the scope
    // answers the path itself, as for an empty path or the name of a subject it knows, without a step of ResolveSubject.
    private readonly record struct ScopedStart(IInterceptorSubject Subject, int RemainingStart, bool IsAnsweredByScope);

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
