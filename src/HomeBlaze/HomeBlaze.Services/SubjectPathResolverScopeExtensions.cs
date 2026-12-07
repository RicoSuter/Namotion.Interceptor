using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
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
    // A named subject further below than this is not followed up to its scope.
    private const int MaximumNamedSubjectDepth = 64;

    /// <summary>
    /// Resolves a subject from a path for a viewer. A relative path resolves from the scope of <paramref name="from"/>,
    /// and its first segment can be a name the scope knows. Without a scope this is
    /// <see cref="SubjectPathResolver.ResolveSubject"/> relative to <paramref name="from"/>. Null unless the viewer may
    /// read every member the path reads through, see <see cref="SubjectPathResolver.ResolveSubject"/>; a name the scope
    /// knows reads through the members that hold its subject below the scope.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The path to resolve.</param>
    /// <param name="style">Path style (Canonical or Route).</param>
    /// <param name="from">The subject the path is relative to, through its scope.</param>
    /// <param name="permissions">The permissions of the viewer.</param>
    public static IInterceptorSubject? ResolveScopedSubject(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from,
        IUserPermissions permissions)
    {
        if (path.StartsWith('/'))
        {
            return resolver.ResolveSubject(path, style, from, permissions);
        }

        if (GetScopedStart(path, from, permissions) is not { } start)
        {
            // ResolveSubject reads the paths version before it finds a parent step ambiguous or not readable, which a
            // caller that tracks its reads depends on to resolve again once the graph changes.
            _ = resolver.PathsVersion;
            return null;
        }

        return start.RemainingStart == path.Length && start.IsAnsweredByScope
            ? start.Subject
            : resolver.ResolveSubject(GetRelativePath(path, start.RemainingStart), style, start.Subject, permissions);
    }

    /// <summary>
    /// Gets the absolute path that a path spells from <paramref name="from"/> as <see cref="ResolveScopedSubject"/>
    /// resolves it: the path itself when it is absolute, else the path of the subject it starts at, after its parent
    /// steps or at the name the scope knows, followed by its remaining segments. Null when that subject has no path,
    /// one of its parent steps is ambiguous, or the scope knows the name of a subject it does not hold.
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

        if (GetScopedStart(path, from, FixedPermissions.Unrestricted) is not { } start ||
            resolver.GetPath(start.Subject, style) is not { } startPath)
        {
            return null;
        }

        return start.RemainingStart == path.Length
            ? startPath
            : string.Concat(startPath.AsSpan().TrimEnd('/'), "/", path.AsSpan(start.RemainingStart));
    }

    // Where a relative path starts for a viewer: at the scope of from, or at from without one; after "./" or the ".."
    // steps over single parents that the viewer may read up through, to a subject they are shown; or at the subject the
    // scope knows by the first segment, held below the scope through members the viewer may read. Null after a parent
    // step that is ambiguous, not readable or leaves the registry, or for a named subject not held readably below.
    private static ScopedStart? GetScopedStart(string path, IInterceptorSubject from, IUserPermissions permissions)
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
                if (start.TryGetRegisteredSubject()?.Parents is not [var parent] || !permissions.CanRead(parent.Property))
                {
                    return null;
                }

                start = parent.Property.Subject;
            }

            // The members below are checked on the way down, which shows each subject they lead to only when this one is shown.
            return permissions.IsVisible(start) ? new ScopedStart(start, index, IsAnsweredByScope: false) : null;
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
        if (scope.TryGetNamedSubject(separator < 0 ? path : path[..separator]) is not { } named)
        {
            return new ScopedStart(start, 0, IsAnsweredByScope: false);
        }

        return IsHeldReadablyBelow(named, start, permissions)
            ? new ScopedStart(named, separator < 0 ? path.Length : separator + 1, IsAnsweredByScope: true)
            : null;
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
    /// Resolves the property a path ends at. The last segment of the path is the property name, and the part before it is
    /// resolved by <see cref="ResolveScopedSubject"/>. The property itself is not checked.
    /// </summary>
    public static RegisteredSubjectProperty? ResolveScopedProperty(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from,
        IUserPermissions permissions)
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

        var subject = resolver.ResolveScopedSubject(lastSlash == 0 ? "/" : path[..lastSlash], style, from, permissions);
        return subject?.TryGetRegisteredProperty(propertyName);
    }

    /// <summary>
    /// Resolves a property for showing its value, for example in a page expression or a value widget: the same as
    /// <see cref="ResolveScopedProperty"/>, except that a property that is not
    /// <see cref="SubjectRegistryExtensions.IsDisplayable"/>, such as a secret configuration property, resolves to null,
    /// as if it did not exist. The property itself is not checked; <see cref="ResolveReadableProperty"/> checks it as well.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="style">Path style (Canonical or Route).</param>
    /// <param name="from">The subject the path is relative to, through its scope.</param>
    /// <param name="permissions">The permissions of the viewer, see <see cref="ResolveScopedSubject"/>.</param>
    public static RegisteredSubjectProperty? ResolveScopedDisplayableProperty(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from,
        IUserPermissions permissions)
    {
        return resolver.ResolveScopedProperty(path, style, from, permissions).AsDisplayable();
    }

    /// <summary>
    /// Resolves the property a canonical path ends at for showing its value to a viewer, for example in a page expression
    /// or a value widget: the displayable property that
    /// <see cref="ResolveScopedDisplayableProperty"/> finds, when the viewer may read every member the path reads through,
    /// see <see cref="ResolveScopedSubject"/>,
    /// and is shown its value, see <see cref="IUserPermissions.CanRead"/>; otherwise null. The one place
    /// where a path that shows a value to a viewer is checked.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The canonical path of the property.</param>
    /// <param name="from">The subject the path is relative to, through its scope.</param>
    /// <param name="permissions">The permissions of the viewer.</param>
    public static RegisteredSubjectProperty? ResolveReadableProperty(
        this SubjectPathResolver resolver,
        string path,
        IInterceptorSubject from,
        IUserPermissions permissions)
    {
        var property = resolver.ResolveScopedDisplayableProperty(path, PathStyle.Canonical, from, permissions);
        return property is not null && permissions.CanRead(property) ? property : null;
    }

    /// <summary>
    /// Resolves the value for display of the property that <see cref="ResolveScopedDisplayableProperty"/> finds for the
    /// path, as the viewer is shown it, see <see cref="IUserPermissions.GetValue"/>; null when the viewer may not read the
    /// property, see <see cref="IUserPermissions.CanRead"/>. The value of a property that is not displayable is never
    /// returned.
    /// </summary>
    public static object? ResolveScopedValue(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from,
        IUserPermissions permissions) =>
        resolver.ResolveScopedDisplayableProperty(path, style, from, permissions) is { } property && permissions.CanRead(property)
            ? permissions.GetValue(property)
            : null;

    // A name stands for a subject somewhere below the scope, so a path through it reads the members that hold the subject
    // on the way up to the scope. A subject held by more than one parent tries each link the viewer may read.
    private static bool IsHeldReadablyBelow(IInterceptorSubject subject, IInterceptorSubject scope, IUserPermissions permissions)
    {
        HashSet<IInterceptorSubject>? searched = null;
        return IsHeldReadablyBelow(subject, scope, permissions, MaximumNamedSubjectDepth, ref searched);
    }

    // Follows a single readable parent in a loop and searches each readable parent of a subject with several. A subject
    // with several parents is searched once, so that shared ancestors do not multiply the work; one first reached too deep
    // to get to the scope stays refused, which fails closed.
    private static bool IsHeldReadablyBelow(
        IInterceptorSubject subject,
        IInterceptorSubject scope,
        IUserPermissions permissions,
        int remainingDepth,
        ref HashSet<IInterceptorSubject>? searched)
    {
        var current = subject;
        for (; remainingDepth > 0; remainingDepth--)
        {
            if (ReferenceEquals(current, scope))
            {
                return true;
            }

            var parents = current.TryGetRegisteredSubject()?.Parents ?? [];
            if (parents.Length > 1)
            {
                searched ??= new HashSet<IInterceptorSubject>(ReferenceEqualityComparer.Instance);
                if (!searched.Add(current))
                {
                    return false;
                }

                foreach (var parent in parents)
                {
                    if (permissions.CanRead(parent.Property) &&
                        IsHeldReadablyBelow(parent.Property.Subject, scope, permissions, remainingDepth - 1, ref searched))
                    {
                        return true;
                    }
                }

                return false;
            }

            if (parents.Length == 0 || !permissions.CanRead(parents[0].Property))
            {
                return false;
            }

            current = parents[0].Property.Subject;
        }

        return false;
    }
}
