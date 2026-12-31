namespace HomeBlaze.Components.Abstractions.Navigation;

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
    /// resolving it unescapes a key containing '%' twice and splits a key containing '/'. An endpoint that only has the
    /// route value uses <see cref="EscapeRouteValue"/>.
    /// </remarks>
    /// <param name="baseRelativeUrl">The URL relative to the base URI, for example from <c>NavigationManager.ToBaseRelativePath</c>.</param>
    /// <param name="prefix">The first path segment of the route, for example "pages".</param>
    public static string? GetEscapedPathBelow(string baseRelativeUrl, string prefix)
    {
        var end = baseRelativeUrl.AsSpan().IndexOfAny('?', '#');
        var path = end >= 0 ? baseRelativeUrl[..end] : baseRelativeUrl;
        if (path.Equals(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return path.Length > prefix.Length && path[prefix.Length] == '/' && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? path[(prefix.Length + 1)..].TrimEnd('/')
            : null;
    }

    /// <summary>
    /// Escapes the value of a catch-all route parameter such as <c>{**path}</c> again, which ASP.NET Core has unescaped, so
    /// that it can be passed to the path resolver. Returns the path without leading slashes, so that it is not absolute,
    /// and an empty string for null.
    /// </summary>
    /// <remarks>
    /// ASP.NET Core leaves an escaped slash as <c>%2F</c>, which this keeps. A key that contains the text "%2F" itself
    /// is therefore not found.
    /// </remarks>
    public static string EscapeRouteValue(string? routeValue) =>
        string.Join('/', (routeValue ?? string.Empty).TrimStart('/').Split('/').Select(Uri.EscapeDataString))
            .Replace("%252F", "%2F", StringComparison.OrdinalIgnoreCase);
}
