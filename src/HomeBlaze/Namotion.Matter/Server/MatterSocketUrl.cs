using System.Diagnostics.CodeAnalysis;

namespace Namotion.Matter.Server;

/// <summary>Reads the server URL of a Unix domain socket: <c>unix:///path/to/socket</c> with the socket's absolute path.</summary>
public static class MatterSocketUrl
{
    /// <summary>
    /// Gets the path a socket URL names; returns false for a URL that is not <c>unix:///absolute/path</c>: another
    /// scheme, a host (<c>unix://folder/socket</c> reads <c>folder</c> as one), user information, a port, a query or a
    /// fragment, and a path that is not an absolute Unix path, is the root, names a folder or contains a control
    /// character.
    /// </summary>
    public static bool TryGetPath(Uri url, [NotNullWhen(true)] out string? socketPath)
    {
        ArgumentNullException.ThrowIfNull(url);
        socketPath = null;
        if (!url.IsAbsoluteUri || url.Scheme != "unix" || url.Host.Length > 0)
        {
            return false;
        }

        if (url.UserInfo.Length > 0 || !url.IsDefaultPort)
        {
            return false;
        }

        if (url.Query.Length > 0 || url.Fragment.Length > 0)
        {
            return false;
        }

        var path = url.LocalPath;
        if (!IsAbsoluteUnixSocketPath(path))
        {
            return false;
        }

        socketPath = path;
        return true;
    }

    private static bool IsAbsoluteUnixSocketPath(string path) =>
        path.Length > 1 && path[0] == '/' && path[^1] != '/' && !ContainsControlCharacter(path);

    private static bool ContainsControlCharacter(string path) =>
        path.AsSpan().ContainsAnyInRange('\0', '\u001F') || path.Contains('\u007F', StringComparison.Ordinal);
}
