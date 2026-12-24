using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using Namotion.Interceptor;

namespace HomeBlaze.Services;

/// <summary>
/// Resolves how a subject appears in navigation from its page, its metadata and what the subject provides itself.
/// </summary>
public static class SubjectNavigationExtensions
{
    /// <summary>
    /// The icon name of a subject that provides none.
    /// </summary>
    public const string DefaultNavigationIconName = "Article";

    /// <summary>
    /// Gets the navigation title of a subject. Fallback chain: page navigation title, <c>navTitle</c> of its metadata,
    /// <see cref="ITitleProvider"/>, the formatted key, the type name.
    /// </summary>
    public static string GetNavigationTitle(this IInterceptorSubject subject, string? propertyKey = null)
    {
        if (subject is IPage page && !string.IsNullOrEmpty(page.NavigationTitle))
            return page.NavigationTitle;

        if (subject.GetMetadata().GetString(MetadataKeys.NavigationTitle) is { } metadataTitle)
            return metadataTitle;

        if (subject is ITitleProvider titleProvider && !string.IsNullOrEmpty(titleProvider.Title))
            return titleProvider.Title;

        return subject.GetDefaultNavigationTitle(propertyKey);
    }

    /// <summary>
    /// Gets the navigation title of a subject without reading the subject: the formatted key, else the type name.
    /// </summary>
    public static string GetDefaultNavigationTitle(this IInterceptorSubject subject, string? propertyKey = null)
        => !string.IsNullOrEmpty(propertyKey) ? FormatPropertyKey(propertyKey) : subject.GetType().Name;

    /// <summary>
    /// Gets the semantic icon name of a subject in navigation (e.g., "Folder", "Article"), not the MudBlazor icon.
    /// Fallback chain: page navigation icon, <c>icon</c> of its metadata, <see cref="IIconProvider"/>, <c>Article</c>.
    /// </summary>
    public static string GetNavigationIconName(this IInterceptorSubject subject)
    {
        if (subject is IPage page && !string.IsNullOrEmpty(page.NavigationIconName))
            return page.NavigationIconName;

        if (subject.GetMetadata().GetString(MetadataKeys.Icon) is { } metadataIcon)
            return metadataIcon;

        if (subject is IIconProvider iconProvider && !string.IsNullOrEmpty(iconProvider.IconName))
            return iconProvider.IconName;

        return DefaultNavigationIconName;
    }

    /// <summary>
    /// Gets where a subject appears in navigation: from its page, else its metadata, else the sidebar.
    /// </summary>
    public static NavigationLocation GetNavigationLocation(this IInterceptorSubject subject)
    {
        if (subject is IPage page)
            return page.PageLocation;

        return subject.GetMetadata().GetEnum<NavigationLocation>(MetadataKeys.Location) ?? NavigationLocation.NavBar;
    }

    /// <summary>
    /// Gets the top bar alignment of a subject: from its page, else its metadata, else left.
    /// </summary>
    public static AppBarAlignment GetAppBarAlignment(this IInterceptorSubject subject)
    {
        if (subject is IPage page)
            return page.AppBarAlignment;

        return subject.GetMetadata().GetEnum<AppBarAlignment>(MetadataKeys.Alignment) ?? AppBarAlignment.Left;
    }

    private static string FormatPropertyKey(string key)
    {
        var name = Path.GetFileNameWithoutExtension(key);
        if (string.IsNullOrEmpty(name))
            return key;

        var words = name
            .Replace("-", " ")
            .Replace("_", " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return string.Join(" ", words.Select(word =>
            word.Length > 0 ? char.ToUpper(word[0]) + word[1..].ToLower() : word));
    }
}
