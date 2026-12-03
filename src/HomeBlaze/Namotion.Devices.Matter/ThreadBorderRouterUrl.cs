namespace Namotion.Devices.Matter;

/// <summary>The address of an OpenThread Border Router: <c>unix:///path/to/socket</c>, <c>http://host:8081</c> or <c>https://host</c>.</summary>
public static class ThreadBorderRouterUrl
{
    internal const string UnixScheme = "unix";

    /// <summary>Gets whether the URL can be used as <see cref="MatterController.ThreadBorderRouterUrl"/>: it has no path, except to a socket, and no user, query or fragment.</summary>
    public static bool IsValid(string? url) => TryParse(url) is not null;

    /// <summary>Reads a URL, or returns null when it is not valid.</summary>
    internal static Uri? TryParse(string? text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || url is not { UserInfo: "", Query: "", Fragment: "" })
        {
            return null;
        }

        return IsSocket(url) || IsServer(url) ? url : null;
    }

    private static bool IsSocket(Uri url) => url.Scheme == UnixScheme && url.Host.Length == 0 && url.LocalPath.Length > 1;

    private static bool IsServer(Uri url) => (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps) && url.AbsolutePath == "/";
}
