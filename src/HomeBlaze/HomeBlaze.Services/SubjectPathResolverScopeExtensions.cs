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
        IUserPermissions permissions) =>
        ResolveScopedSubjectCore(resolver, path, style, from, permissions, checksNamedSubjectLinks: true);

    /// <summary>
    /// Resolves a subject from a path as <see cref="ResolveScopedSubject"/> does, but for no viewer: it checks no
    /// permission, and a name the scope knows resolves also while its subject is not held below the scope.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The path to resolve.</param>
    /// <param name="style">Path style (Canonical or Route).</param>
    /// <param name="from">The subject the path is relative to, through its scope.</param>
    public static IInterceptorSubject? ResolveScopedSubjectUnchecked(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from) =>
        ResolveScopedSubjectCore(resolver, path, style, from, FixedPermissions.Unrestricted, checksNamedSubjectLinks: false);

    private static IInterceptorSubject? ResolveScopedSubjectCore(
        SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject from,
        IUserPermissions permissions,
        bool checksNamedSubjectLinks)
    {
        var scope = from.TryGetFirstParentOrSelf<IPathScope>();
        if (scope is not IInterceptorSubject scopeSubject)
        {
            return resolver.ResolveSubject(path, style, from, permissions);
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
            return resolver.ResolveSubject(path, style, scopeSubject, permissions);
        }

        var separator = path.IndexOf('/');
        var named = scope.TryGetNamedSubject(separator < 0 ? path : path[..separator]);
        if (named is null)
        {
            return resolver.ResolveSubject(path, style, scopeSubject, permissions);
        }

        if (checksNamedSubjectLinks && !IsHeldReadablyBelow(named, scopeSubject, permissions))
        {
            return null;
        }

        return separator < 0 ? named : resolver.ResolveSubject("./" + path[(separator + 1)..], style, named, permissions);
    }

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
