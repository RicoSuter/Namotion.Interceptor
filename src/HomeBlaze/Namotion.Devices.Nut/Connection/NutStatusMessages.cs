using System.Net.Sockets;
using Namotion.Devices.Nut.Protocol;

namespace Namotion.Devices.Nut.Connection;

/// <summary>
/// The status messages of a <see cref="NutServer"/>. None contains the password.
/// </summary>
internal static class NutStatusMessages
{
    internal const string NoHostAddress = "No host address configured";
    internal const string InvalidPort = "The port must be between 1 and 65535.";
    internal const string InvalidCredentials = "The username or password contains control characters.";
    internal const string Connecting = "Connecting...";
    internal const string LoginRejected = "Login rejected. Check the username and password.";
    internal const string NoAnswer = "The NUT server did not answer in time.";

    /// <returns>The text a status message shows for a failure.</returns>
    internal static string Describe(Exception exception) => exception switch
    {
        NutException { Code: "ACCESS-DENIED" or "USERNAME-REQUIRED" or "PASSWORD-REQUIRED" } => LoginRejected,
        TimeoutException => NoAnswer,
        SocketException socket => $"Cannot connect to the NUT server: {socket.Message}",
        _ => exception.Message
    };
}
