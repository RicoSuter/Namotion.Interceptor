using System.Net.Sockets;

namespace Namotion.Devices.Matter;

/// <summary>Reads why connecting to a Unix domain socket failed.</summary>
internal static class UnixSockets
{
    /// <summary>
    /// Gets whether no socket file exists at the path, which Linux and macOS report as
    /// <see cref="SocketError.AddressNotAvailable"/>. Any other socket error, such as a folder without access, says nothing
    /// about whether the socket exists.
    /// </summary>
    public static bool IsMissing(Exception exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is SocketException socketException)
            {
                return socketException.SocketErrorCode == SocketError.AddressNotAvailable;
            }
        }

        return false;
    }
}
