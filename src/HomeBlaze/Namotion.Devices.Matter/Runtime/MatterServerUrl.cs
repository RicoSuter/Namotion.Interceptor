using System.Diagnostics.CodeAnalysis;
using Namotion.Matter.Server;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>The rules for the URLs of the Matter server and of the Thread border router, which can be reached over a Unix domain socket.</summary>
internal static class MatterServerUrl
{
    /// <summary>Why a socket URL cannot be used on Windows, where matterjs-server does not run.</summary>
    public const string WindowsSocketError = "unix:// URLs are not supported on Windows, where matterjs-server does not run; use ws://host:5580/ws.";

    /// <summary>
    /// Parses a server URL; returns false with the reason, in words for the person entering it, when it is not a
    /// <c>ws://</c> or <c>wss://</c> URL or a socket (see <see cref="IsSocket"/>), or a socket on Windows.
    /// </summary>
    public static bool TryParse(string? serverUrl, [NotNullWhen(true)] out Uri? url, [NotNullWhen(false)] out string? error)
    {
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out url) || url.Scheme is not ("unix" or "ws" or "wss"))
        {
            error = "Enter a unix://, ws:// or wss:// URL.";
        }
        else if (url.Scheme == "unix" && OperatingSystem.IsWindows())
        {
            error = WindowsSocketError;
        }
        else if (url.Scheme == "unix" && !IsSocket(url))
        {
            error = "Enter the socket as an absolute path: unix:///path/to/socket.";
        }
        else
        {
            error = null;
            return true;
        }

        url = null;
        return false;
    }

    /// <summary>Gets why a Thread border router URL cannot be used, or null when it can or is empty; see <see cref="MatterController.GetThreadBorderRouterUrlError"/>.</summary>
    public static string? GetThreadBorderRouterError(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || TryParseThreadBorderRouter(url, out _))
        {
            return null;
        }

        return OperatingSystem.IsWindows() && Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme == "unix"
            ? "unix:// URLs are not supported on Windows, where the border router does not run; use http://host:port."
            : "Enter a unix:///path, http://host:port or https://host URL, or leave it empty.";
    }

    /// <summary>Parses a Thread border router URL; returns false when it cannot be used, see <see cref="GetThreadBorderRouterError"/>.</summary>
    public static bool TryParseThreadBorderRouter(string? text, [NotNullWhen(true)] out Uri? url)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out url) && url is { UserInfo: "", Query: "", Fragment: "" } && (IsSocketOutsideWindows(url) || IsHttpAddress(url)))
        {
            return true;
        }

        url = null;
        return false;
    }

    /// <summary>
    /// Gets whether a URL names a Unix domain socket by its absolute Unix path, <c>unix:///path/to/socket</c>, by the
    /// rule of <see cref="MatterSocketUrl.TryGetPath"/>.
    /// </summary>
    public static bool IsSocket(Uri url) => MatterSocketUrl.TryGetPath(url, out _);

    private static bool IsSocketOutsideWindows(Uri url) => !OperatingSystem.IsWindows() && IsSocket(url);

    private static bool IsHttpAddress(Uri url) => url.Scheme is "http" or "https" && url.AbsolutePath == "/";
}
