using System.Net.Sockets;

namespace Namotion.Devices.Matter;

/// <summary>Reads why connecting to a Unix domain socket failed.</summary>
internal static class UnixSockets
{
    /// <summary>
    /// Gets whether connecting to a Unix domain socket failed because no socket file exists at its path. Linux and macOS
    /// report that as <see cref="SocketError.AddressNotAvailable"/>. Windows reports <see cref="SocketError.ConnectionRefused"/>,
    /// as for a socket file without a server, so there the file is looked up as well. Any other socket error, such as a
    /// folder without access, says nothing about whether the socket exists.
    /// </summary>
    public static bool IsMissing(Exception exception, string socketPath)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is SocketException socketException)
            {
                return socketException.SocketErrorCode == SocketError.AddressNotAvailable ||
                       (OperatingSystem.IsWindows() && socketException.SocketErrorCode == SocketError.ConnectionRefused && !File.Exists(socketPath));
            }
        }

        return false;
    }
}
