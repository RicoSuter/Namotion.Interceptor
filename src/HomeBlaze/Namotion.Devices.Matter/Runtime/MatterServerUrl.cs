using System.Diagnostics.CodeAnalysis;
using Namotion.Matter.Server;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>The rule for the URL of the Matter server, and of other services reached over a Unix domain socket.</summary>
internal static class MatterServerUrl
{
    /// <summary>Why a socket URL cannot be used on Windows, where matterjs-server does not run.</summary>
    public const string WindowsSocketError = "matterjs-server does not run on Windows, so it has no socket here. Enter the WebSocket URL of a server on another machine: ws://host:5580/ws.";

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

    /// <summary>
    /// Gets whether a URL names a Unix domain socket by its absolute Unix path, <c>unix:///path/to/socket</c>, by the
    /// rule of <see cref="MatterSocketUrl.TryGetPath"/>.
    /// </summary>
    public static bool IsSocket(Uri url) => MatterSocketUrl.TryGetPath(url, out _);
}
