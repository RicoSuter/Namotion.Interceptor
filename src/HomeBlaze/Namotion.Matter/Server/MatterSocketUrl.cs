using System.Diagnostics.CodeAnalysis;

namespace Namotion.Matter.Server;

/// <summary>Reads the server URL of a Unix domain socket: <c>unix:///path/to/socket</c> with the socket's absolute path.</summary>
public static class MatterSocketUrl
{
    /// <summary>
    /// Gets the path a socket URL names; returns false for another scheme, a URL with a host, which
    /// <c>unix://folder/socket</c> would read as one, a query or a fragment, and a path that is not an absolute Unix
    /// path, is the root or names a folder.
    /// </summary>
    public static bool TryGetPath(Uri url, [NotNullWhen(true)] out string? socketPath)
    {
        ArgumentNullException.ThrowIfNull(url);
        socketPath = null;
        if (!url.IsAbsoluteUri || url.Scheme != "unix" || url.Host.Length > 0)
        {
            return false;
        }

        if (url.Query.Length > 0 || url.Fragment.Length > 0)
        {
            return false;
        }

        var path = url.LocalPath;
        if (path.Length < 2 || path[0] != '/' || path[^1] == '/')
        {
            return false;
        }

        socketPath = path;
        return true;
    }
}
