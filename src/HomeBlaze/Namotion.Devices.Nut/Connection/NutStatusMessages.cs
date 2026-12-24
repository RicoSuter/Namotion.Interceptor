using System.Net.Sockets;
using Namotion.Devices.Nut.Protocol;

namespace Namotion.Devices.Nut.Connection;

/// <summary>
/// The status messages of a <see cref="NutServer"/>.
/// </summary>
internal static class NutStatusMessages
{
    internal const string NoHostAddress = "No host address configured";
    internal const string InvalidPort = "The port must be between 1 and 65535.";
    internal const string Connecting = "Connecting...";
    internal const string NoAnswer = "The NUT server did not answer in time.";

    /// <returns>The text a status message shows for a failure.</returns>
    internal static string Describe(Exception exception) => exception switch
    {
        TimeoutException => NoAnswer,
        SocketException socket => $"Cannot connect to the NUT server: {socket.Message}",
        _ => exception.Message
    };
}
