using System.Globalization;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Services;

public static class SubjectPathResolverExtensions
{
    /// <summary>
    /// Resolves the subject a path leads to for showing it to a viewer: the subject that
    /// <see cref="SubjectPathResolver.ResolveSubject(string, PathStyle, IInterceptorSubject?, IUserPermissions?)"/> finds
    /// when the viewer may read every member the path reads through, and that the viewer is shown, see
    /// <see cref="IUserPermissions.IsVisible"/>; otherwise null, as for a path that leads nowhere. The one place where a path
    /// that shows a subject to a viewer is checked, as the subject browser checks its path.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The path of the subject.</param>
    /// <param name="style">Path style (Canonical or Route).</param>
    /// <param name="relativeTo">Base subject for relative paths.</param>
    /// <param name="permissions">The permissions of the viewer.</param>
    public static IInterceptorSubject? ResolveShownSubject(
        this SubjectPathResolver resolver,
        string path,
        PathStyle style,
        IInterceptorSubject? relativeTo,
        IUserPermissions permissions) =>
        resolver.ResolveSubject(path, style, relativeTo, permissions) is { } subject && permissions.IsVisible(subject) ? subject : null;

    /// <summary>
    /// Gets the first path to the subject that leads to it for the viewer, see <see cref="ResolveShownSubject"/>, so that an
    /// address shown to the viewer never names a branch the roles hide; null when there is none.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="subject">The subject.</param>
    /// <param name="style">Path style (Canonical or Route).</param>
    /// <param name="permissions">The permissions of the viewer.</param>
    public static string? GetShownPath(
        this SubjectPathResolver resolver,
        IInterceptorSubject subject,
        PathStyle style,
        IUserPermissions permissions)
    {
        foreach (var path in resolver.GetPaths(subject, style))
        {
            if (ReferenceEquals(resolver.ResolveShownSubject(path, style, relativeTo: null, permissions), subject))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the property a canonical path ends at for showing its value to a viewer, relative to a subject itself and
    /// not to the page that holds it: the last segment of the path is the property name, and the part before it is resolved
    /// from <paramref name="from"/>. The property resolves when it is <see cref="SubjectRegistryExtensions.IsDisplayable"/>,
    /// the viewer may read every member the path reads through, see
    /// <see cref="SubjectPathResolver.ResolveSubject(string, PathStyle, IInterceptorSubject?, IUserPermissions?)"/>, and is
    /// shown its value, see <see cref="UserPermissionsExtensions.CanReadShown(IUserPermissions, RegisteredSubjectProperty)"/>; otherwise null.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="path">The canonical path of the property.</param>
    /// <param name="from">The subject the path is relative to.</param>
    /// <param name="permissions">The permissions of the viewer.</param>
    public static RegisteredSubjectProperty? ResolveShownPropertyFrom(
        this SubjectPathResolver resolver,
        string path,
        IInterceptorSubject from,
        IUserPermissions permissions)
    {
        var lastSlash = path.LastIndexOf('/');
        var name = lastSlash < 0 ? path : path[(lastSlash + 1)..];
        if (name.Length == 0)
        {
            return null;
        }

        var owner = lastSlash < 0 ? from : resolver.ResolveSubject(lastSlash == 0 ? "/" : path[..lastSlash], PathStyle.Canonical, from, permissions);
        var property = owner?.TryGetRegisteredProperty(name).AsDisplayable();
        return property is not null && permissions.CanReadShown(property) ? property : null;
    }

    /// <summary>
    /// Finds a child subject by index in a collection/dictionary property.
    /// Used by SubjectBrowser and other navigation components.
    /// </summary>
    public static IInterceptorSubject? FindChildByIndex(RegisteredSubjectProperty property, string indexStr)
    {
        var value = property.GetValue();
        return value is not null ? FindChildByIndex(property, value, indexStr) : null;
    }

    /// <summary>
    /// Finds a child subject in <paramref name="value"/>, the current value of <paramref name="property"/>. A
    /// dictionary key matches when its invariant text, see <see cref="PathExtensions.FormatPathIndex"/>, equals
    /// <paramref name="indexText"/>.
    /// </summary>
    internal static IInterceptorSubject? FindChildByIndex(RegisteredSubjectProperty property, object value, string indexText)
    {
        if (property.IsSubjectDictionary)
        {
            // Finds a string key, so that only a dictionary with other keys pays for the scan below.
            var child = SubjectLookup.FindSubjectInDictionary(value, indexText);
            if (child is not null || SubjectLookup.GetDictionaryKeyType(value.GetType()) == typeof(string))
                return child;

            // The registered children are the entries of the dictionary's last assignment, so an entry added in place
            // without assigning the dictionary again is not found.
            foreach (var entry in property.Children)
            {
                if (entry.Index is not null && KeyTextEquals(entry.Index, indexText))
                    return entry.Subject;
            }

            return null;
        }

        if (property.IsSubjectCollection && int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            return SubjectLookup.FindSubjectInCollection(value, index);

        return null;
    }

    // Mirrors PathSyntax.KeyTextEquals of the registry, which is internal.
    private static bool KeyTextEquals(object key, string text)
    {
        if (key is ISpanFormattable formattable)
        {
            Span<char> buffer = stackalloc char[64];
            if (formattable.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture))
                return buffer[..written].SequenceEqual(text);
        }

        return PathExtensions.FormatPathIndex(key) == text;
    }
}
