using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Components;

/// <summary>
/// Finds the rows of a <see cref="SubjectTable"/>, the headers of its columns and what its rows link to.
/// </summary>
internal static class SubjectTableRows
{
    /// <summary>The widget argument error of a table without a source.</summary>
    public const string MissingSourceError = "Needs a Source: a folder or a property that holds subjects";

    private const string BrowserRoute = "/browser";

    // The unreserved characters of a URI and the separator of the segments.
    private static readonly SearchValues<char> RouteCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~/");

    // Keyed weakly, so that a type of a plugin that is unloaded is not kept alive.
    private static readonly ConditionalWeakTable<Type, HashSet<string>> TypeNames = new();

    // Keyed weakly by the subject of a row; an entry is used while the readable canonical path of the subject is the one it
    // was built for, so a viewer never gets a link built for another viewer's path. The entries are immutable, because the
    // rows of tables of several circuits render in parallel.
    private static readonly ConditionalWeakTable<IInterceptorSubject, LinkEntry> Links = new();

    /// <summary>
    /// Finds the rows of a table. A source that leads to a property that holds subjects gives the subjects of the
    /// property; a source that leads to a subject gives the children of its <see cref="InlinePathsAttribute"/> property.
    /// </summary>
    /// <param name="resolver">The resolver of the source.</param>
    /// <param name="widget">The subject the source is relative to, usually the table.</param>
    /// <param name="source">The path of the source.</param>
    /// <param name="typeName">The full name of a class, base class or interface that a row must have, or null or empty for every row.</param>
    /// <param name="permissions">The permissions of the viewer, for whom a property of the source that it may not read leads nowhere
    /// and who gets no row for a subject it may not see.</param>
    /// <param name="rows">The rows in the order of the source, empty on an error.</param>
    /// <param name="error">The widget argument error, or null.</param>
    /// <returns>Whether the source leads to subjects. A source with no subject of the type gives true and no rows.</returns>
    public static bool TryGetRows(
        SubjectPathResolver resolver,
        IInterceptorSubject widget,
        string? source,
        string? typeName,
        IUserPermissions permissions,
        out ImmutableArray<SubjectPropertyChild> rows,
        [NotNullWhen(false)] out string? error)
    {
        rows = ImmutableArray<SubjectPropertyChild>.Empty;
        if (string.IsNullOrEmpty(source))
        {
            error = MissingSourceError;
            return false;
        }

        var property = FindRowsProperty(resolver, widget, source, permissions);
        if (property is null)
        {
            error = $"Cannot list subjects of: {source}";
            return false;
        }

        // The children are kept by the registry and are not tracked. This read is, so that the table renders
        // again when the property gets other subjects. Do not remove it, although its result is not used.
        _ = property.GetValue();

        error = null;
        rows = Filter(property.Children, typeName, permissions);
        return true;
    }

    /// <summary>
    /// Whether the type, one of its base classes or one of its interfaces has the full name, case-sensitive. A generic type also matches the full name of its definition, like <c>Namespace.IDevice`1</c>.
    /// </summary>
    public static bool MatchesType(Type type, string typeName) =>
        TypeNames.GetValue(type, static type => CollectTypeNames(type)).Contains(typeName);

    /// <summary>
    /// Gets the name of a row: the title of the subject, otherwise its key or index, otherwise the name of its type.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="title">The title of the subject as the viewer may read it, or null.</param>
    public static string GetName(SubjectPropertyChild row, string? title)
    {
        if (!string.IsNullOrEmpty(title))
        {
            return title;
        }

        var key = row.Index?.ToString();
        return string.IsNullOrEmpty(key) ? row.Subject.GetType().Name : key;
    }

    /// <summary>
    /// Gets the header of a column: its label, otherwise the title of the property on the first row that has it,
    /// otherwise the property name.
    /// </summary>
    public static string GetHeader(SubjectTableColumn column, ImmutableArray<SubjectPropertyChild> rows)
    {
        var label = column.Label;
        if (!string.IsNullOrEmpty(label))
        {
            return label;
        }

        var propertyName = column.Property;
        if (string.IsNullOrEmpty(propertyName))
        {
            return string.Empty;
        }

        foreach (var row in rows)
        {
            var property = row.Subject.TryGetRegisteredProperty(propertyName);
            if (property is not null)
            {
                return property.GetDisplayName();
            }
        }

        return propertyName;
    }

    /// <summary>
    /// Gets the address of the subject in the subject browser along the first path that leads to it for the viewer, see
    /// <see cref="SubjectPathResolverExtensions.GetReadablePath"/>, or null when there is none. The address is kept per
    /// subject until that path changes, because it is read on every render of every row.
    /// </summary>
    public static string? GetLink(SubjectPathResolver resolver, IInterceptorSubject subject, IUserPermissions permissions)
    {
        var canonicalPath = resolver.GetReadablePath(subject, PathStyle.Canonical, permissions);
        if (canonicalPath is null)
        {
            return null;
        }

        if (Links.TryGetValue(subject, out var entry) && string.Equals(entry.CanonicalPath, canonicalPath, StringComparison.Ordinal))
        {
            return entry.Link;
        }

        // The route paths are the canonical paths in the same order. A route that no longer leads to the subject for the
        // viewer, as the graph changed since the canonical path was found, is neither shown nor kept.
        var index = IndexOf(resolver.GetPaths(subject, PathStyle.Canonical), canonicalPath);
        var routePaths = resolver.GetPaths(subject, PathStyle.Route);
        if (index < 0 || index >= routePaths.Count ||
            !ReferenceEquals(resolver.ResolveReadableSubject(routePaths[index], PathStyle.Route, relativeTo: null, permissions), subject))
        {
            return null;
        }

        var link = CreateLink(routePaths[index]);
        Links.AddOrUpdate(subject, new LinkEntry(canonicalPath, link));
        return link;
    }

    private static int IndexOf(IReadOnlyList<string> paths, string path)
    {
        for (var index = 0; index < paths.Count; index++)
        {
            if (string.Equals(paths[index], path, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static string CreateLink(string path)
    {
        // A path without a character to escape is used as it is.
        if (path.Length > 1 && path[0] == '/' && !path.AsSpan(1).ContainsAnyExcept(RouteCharacters))
        {
            return BrowserRoute + path;
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return BrowserRoute;
        }

        for (var index = 0; index < segments.Length; index++)
        {
            segments[index] = Uri.EscapeDataString(segments[index]);
        }

        return BrowserRoute + "/" + string.Join('/', segments);
    }

    private sealed record LinkEntry(string CanonicalPath, string Link);

    private static RegisteredSubjectProperty? FindRowsProperty(SubjectPathResolver resolver, IInterceptorSubject widget, string source, IUserPermissions permissions)
    {
        if (ValueReader.ResolveProperty(resolver, widget, source, permissions) is { CanContainSubjects: true } property)
        {
            return property;
        }

        // A property the source ends at that the viewer may not read is not followed as a subject.
        if (ValueReader.ResolveSubject(resolver, widget, source, permissions) is not { } subject)
        {
            return null;
        }

        var propertyName = InlinePathsAttribute.GetInlinePathsPropertyName(subject.GetType());
        var inlineProperty = propertyName is null ? null : subject.TryGetRegisteredProperty(propertyName);
        return inlineProperty is not null && permissions.CanRead(inlineProperty) ? inlineProperty : null;
    }

    private static ImmutableArray<SubjectPropertyChild> Filter(
        ImmutableArray<SubjectPropertyChild> children, string? typeName, IUserPermissions permissions)
    {
        // The builder is only created at the first row that does not match, so a source whose rows all match costs no copy.
        ImmutableArray<SubjectPropertyChild>.Builder? builder = null;
        for (var index = 0; index < children.Length; index++)
        {
            var child = children[index];
            if ((string.IsNullOrEmpty(typeName) || MatchesType(child.Subject.GetType(), typeName)) && permissions.CanRead(child.Subject))
            {
                builder?.Add(child);
            }
            else if (builder is null)
            {
                builder = ImmutableArray.CreateBuilder<SubjectPropertyChild>(children.Length - 1);
                for (var previous = 0; previous < index; previous++)
                {
                    builder.Add(children[previous]);
                }
            }
        }

        return builder is null ? children : builder.DrainToImmutable();
    }

    private static HashSet<string> CollectTypeNames(Type type)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var current = type; current is not null; current = current.BaseType)
        {
            AddNames(names, current);
        }

        foreach (var implemented in type.GetInterfaces())
        {
            AddNames(names, implemented);
        }

        return names;
    }

    private static void AddNames(HashSet<string> names, Type type)
    {
        if (type.FullName is { } name)
        {
            names.Add(name);
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition().FullName is { } definitionName)
        {
            names.Add(definitionName);
        }
    }
}
