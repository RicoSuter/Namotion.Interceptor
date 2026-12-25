namespace HomeBlaze.Services.Navigation;

/// <summary>
/// Reads subject paths from URLs.
/// </summary>
public static class UrlPaths
{
    /// <summary>
    /// Gets the path below a route prefix of a base-relative URL, without query and fragment, with its segments still
    /// escaped as in the URL. Returns an empty string for the prefix itself and null when the URL is not below it.
    /// </summary>
    /// <remarks>
    /// Pass the result to the path resolver, which unescapes each segment. A route parameter is already unescaped, so
    /// resolving it unescapes a key containing '%' twice and splits a key containing '/'.
    /// </remarks>
    /// <param name="baseRelativeUrl">The URL relative to the base URI, for example from <c>NavigationManager.ToBaseRelativePath</c>.</param>
    /// <param name="prefix">The first path segment of the route, for example "pages".</param>
    public static string? GetEscapedPathBelow(string baseRelativeUrl, string prefix)
    {
        var end = baseRelativeUrl.AsSpan().IndexOfAny('?', '#');
        var relativePath = end >= 0 ? baseRelativeUrl[..end] : baseRelativeUrl;

        if (!relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (relativePath.Length == prefix.Length)
        {
            return string.Empty;
        }

        return relativePath[prefix.Length] == '/'
            ? relativePath[(prefix.Length + 1)..].TrimEnd('/')
            : null;
    }
}
