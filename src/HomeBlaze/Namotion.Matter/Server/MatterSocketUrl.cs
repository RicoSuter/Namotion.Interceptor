using System.Diagnostics.CodeAnalysis;

namespace Namotion.Matter.Server;

/// <summary>
/// Converts between the absolute path of a Unix domain socket and its server URL: <c>unix:///path/to/socket</c>, and
/// <c>unix:///C:/path/to/socket</c> for a Windows path. The conversion is the same on every operating system.
/// </summary>
public static class MatterSocketUrl
{
    private const string Scheme = "unix";

    // The authority is empty; a Windows path gets a root slash before its drive letter, so both forms have three slashes.
    private const string EmptyAuthority = "://";
    private const string Root = "/";

    /// <summary>Creates the URL of a socket from its absolute path.</summary>
    /// <exception cref="ArgumentException">The path is not absolute.</exception>
    public static Uri FromPath(string socketPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(socketPath);
        if (IsUnixPath(socketPath))
        {
            return new Uri(Scheme + EmptyAuthority + Escape(socketPath));
        }

        return IsWindowsPath(socketPath)
            ? new Uri(Scheme + EmptyAuthority + Root + Escape(socketPath.Replace('\\', '/')))
            : throw new ArgumentException($"'{socketPath}' is not an absolute path.", nameof(socketPath));
    }

    /// <summary>
    /// Gets the path a socket URL names; returns false for another scheme, a URL with a host, which
    /// <c>unix://folder/socket</c> would read as one, and a path that is relative, the root or a folder.
    /// </summary>
    public static bool TryGetPath(Uri url, [NotNullWhen(true)] out string? socketPath)
    {
        ArgumentNullException.ThrowIfNull(url);
        socketPath = null;
        if (!url.IsAbsoluteUri || url.Scheme != Scheme || url.Host.Length > 0)
        {
            return false;
        }

        // Uri reads a drive letter after the slashes as a DOS path, so unix:///C:/x has the local path C:\x on every system.
        var path = url.LocalPath;
        if (!(IsUnixPath(path) || IsWindowsPath(path)) || path[^1] is '/' or '\\')
        {
            return false;
        }

        socketPath = path;
        return true;
    }

    // Uri escapes spaces itself, but would read these characters as a query, a fragment or an escape.
    private static string Escape(string path)
        => path.Replace("%", "%25", StringComparison.Ordinal).Replace("#", "%23", StringComparison.Ordinal).Replace("?", "%3F", StringComparison.Ordinal);

    private static bool IsUnixPath(string path) => path.Length > 1 && path[0] == '/';

    private static bool IsWindowsPath(string path) => path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';
}
