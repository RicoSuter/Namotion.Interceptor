using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Display;
using HomeBlaze.Services.Navigation;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.Metadata;

/// <summary>
/// A link of metadata as the browser shows it.
/// </summary>
/// <param name="Title">The title to show.</param>
/// <param name="Href">The address to open; null for a broken link.</param>
/// <param name="IsExternal">Whether the address is an http or https address, to be opened in a new tab without opener and referrer.</param>
public sealed record ResolvedMetadataLink(string Title, string? Href, bool IsExternal)
{
    /// <summary>Gets whether the link leads to nothing that may be opened.</summary>
    public bool IsBroken => Href is null;
}

/// <summary>
/// Resolves the links of metadata: a web address opens in a new tab, a mailto address in place, a path to a page opens the page, a path to a
/// subject opens it in the browser, and a path to a property opens its subject in the browser with the row of the
/// property highlighted. A path that leads to nothing, a path through a member the viewer may not read, a path to a subject
/// the viewer may not see or to a property it may not read, and an address that <see cref="MetadataLink.IsAllowedAddress"/>
/// rejects, is a broken link.
/// </summary>
public sealed class MetadataLinkResolver
{
    /// <summary>The query parameter of a browser address that names the property whose row is highlighted.</summary>
    public const string PropertyQueryParameter = "property";

    private readonly SubjectPathResolver _pathResolver;
    private readonly SubjectComponentRegistry _componentRegistry;

    public MetadataLinkResolver(SubjectPathResolver pathResolver, SubjectComponentRegistry componentRegistry)
    {
        _pathResolver = pathResolver;
        _componentRegistry = componentRegistry;
    }

    /// <summary>
    /// Resolves the link for a viewer. Without a title, a path link shows the title of its target and a web link its
    /// address; a path to a target the viewer may not see shows the path, as a path that leads to nothing does.
    /// </summary>
    public ResolvedMetadataLink Resolve(MetadataLink link, IUserPermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        // A file edited by hand can hold any address, such as javascript:, which must never be opened.
        if (link.Url is { } url)
        {
            var isAllowed = MetadataLink.IsAllowedAddress(url);
            return new ResolvedMetadataLink(link.Title ?? url, isAllowed ? url : null, isAllowed && MetadataLink.IsWebAddress(url));
        }

        var path = link.Path ?? string.Empty;
        if (_pathResolver.ResolveSubject(path, PathStyle.Canonical, relativeTo: null, permissions) is { } subject)
        {
            return permissions.CanRead(subject) ? Resolve(subject, null, permissions, link.Title) : CreateBroken(link, path);
        }

        var separator = path.LastIndexOf('/');
        if (separator >= 0 &&
            _pathResolver.ResolveReadableSubject(separator == 0 ? "/" : path[..separator], PathStyle.Canonical, relativeTo: null, permissions) is { } owner &&
            owner.TryGetRegisteredSubject()?.TryGetProperty(path[(separator + 1)..]) is { } property)
        {
            return permissions.CanRead(property) ? Resolve(owner, property.Name, permissions, link.Title) : CreateBroken(link, path);
        }

        return CreateBroken(link, path);
    }

    private static ResolvedMetadataLink CreateBroken(MetadataLink link, string path) =>
        new(link.Title ?? path, null, IsExternal: false);

    /// <summary>
    /// Resolves a link to the subject, or to its property when <paramref name="propertyName"/> is given, which the caller
    /// checked for the viewer. Without a title, the link shows the title of the subject, followed by the name of the
    /// property. The address uses the first path that leads to the subject for the viewer, see
    /// <see cref="SubjectPathResolverExtensions.GetReadablePath"/>. Broken for a subject without such a path and for a
    /// property that the browser does not show as a value, see <see cref="SubjectDisplayExtensions.IsShownAsValue"/>.
    /// </summary>
    public ResolvedMetadataLink Resolve(IInterceptorSubject subject, string? propertyName, IUserPermissions permissions, string? title = null)
    {
        if (propertyName is null)
        {
            string? href = null;
            if (_componentRegistry.HasComponent(subject.GetType(), SubjectComponentType.Page))
            {
                if (_pathResolver.GetReadablePath(subject, PathStyle.Canonical, permissions) is { } canonicalPath)
                {
                    href = $"pages{canonicalPath}";
                }
            }
            else if (_pathResolver.GetReadablePath(subject, PathStyle.Route, permissions) is { } routePath)
            {
                href = BrowserUrls.FromRoutePath(routePath);
            }

            return new ResolvedMetadataLink(title ?? subject.GetTitle(), href, IsExternal: false);
        }

        // A property that the browser does not show has no row to highlight.
        var property = subject.TryGetRegisteredSubject()?.TryGetProperty(propertyName);
        title ??= property is not null
            ? $"{subject.GetTitle()} {property.GetDisplayName()}"
            : $"{subject.GetTitle()} {propertyName}";
        var propertyHref = property is not null && property.IsShownAsValue() && _pathResolver.GetReadablePath(subject, PathStyle.Route, permissions) is { } ownerRoutePath
            ? $"{BrowserUrls.FromRoutePath(ownerRoutePath)}?{PropertyQueryParameter}={Uri.EscapeDataString(propertyName)}"
            : null;
        return new ResolvedMetadataLink(title, propertyHref, IsExternal: false);
    }
}
