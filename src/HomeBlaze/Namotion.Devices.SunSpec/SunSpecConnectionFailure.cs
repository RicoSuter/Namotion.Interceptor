using System.Net.Sockets;
using Namotion.Interceptor.Modbus.Client;

namespace Namotion.Devices.SunSpec;

/// <summary>
/// Classifies the errors a <see cref="SunSpecDevice"/> source reports and names their cause for the status.
/// </summary>
internal static class SunSpecConnectionFailure
{
    /// <summary>
    /// The status message of a refused connection.
    /// </summary>
    public const string ConnectionRefusedMessage = "Connection refused: the device may accept only one Modbus TCP client";

    private const string CannotBeReachedMessage = "The device cannot be reached";

    /// <summary>
    /// Gets whether <paramref name="exception"/> or one of its inner exceptions is a timeout, a reply that does not fit,
    /// or a socket or IO error such as a refused, reset or closed connection.
    /// </summary>
    public static bool IsConnectionFailure(Exception exception)
        => HasInChain(exception, static current => current is TimeoutException or ModbusProtocolException or IOException or SocketException);

    /// <summary>
    /// Gets whether <paramref name="exception"/> or one of its inner exceptions is a refused connection.
    /// </summary>
    public static bool IsConnectionRefused(Exception exception)
        => HasInChain(exception, static current => current is SocketException { SocketErrorCode: SocketError.ConnectionRefused });

    /// <summary>
    /// Gets what the status names as the cause of a growing reconnect delay: no data for <paramref name="valueExpiry"/>
    /// after <see cref="SunSpecDevice.SourceRestart.NoData"/>, otherwise <see cref="GetConnectionFailureCause"/>.
    /// </summary>
    public static string GetBackOffCause(SunSpecDevice.SourceRestart restart, Exception? lastError, TimeSpan valueExpiry)
        => restart == SunSpecDevice.SourceRestart.NoData
            ? $"The device delivered no data for {valueExpiry.TotalSeconds:0} seconds"
            : GetConnectionFailureCause(lastError);

    /// <summary>
    /// Gets what the status names as the cause of a connection failure: a refused connection, a reply that does not fit,
    /// a device that stopped answering, a device that cannot be reached (no error, or a socket error other than a
    /// refused or closed connection, such as an unreachable host or an unresolved name), or otherwise a closed connection.
    /// </summary>
    public static string GetConnectionFailureCause(Exception? exception)
    {
        if (exception is null)
        {
            return CannotBeReachedMessage;
        }

        if (IsConnectionRefused(exception))
        {
            return ConnectionRefusedMessage;
        }

        // The connection wraps a frame it cannot delimit in an IOException.
        if (HasInChain(exception, static current => current is ModbusProtocolException or InvalidDataException))
        {
            return "The device answered with a reply that does not fit";
        }

        if (HasInChain(exception, static current => current is TimeoutException))
        {
            return "The device stopped answering";
        }

        return HasInChain(exception, static current => current is SocketException socketException && !IsClosedConnection(socketException.SocketErrorCode))
            ? CannotBeReachedMessage
            : "The device closed the connection";
    }

    private static bool IsClosedConnection(SocketError error)
        => error switch
        {
            SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown => true,
            SocketError.Disconnecting or SocketError.NotConnected => true,
            _ => false
        };

    private static bool HasInChain(Exception exception, Func<Exception, bool> predicate)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (predicate(current))
            {
                return true;
            }
        }

        return false;
    }
}
