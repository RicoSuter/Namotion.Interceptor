namespace Namotion.Interceptor.Modbus.Client;

/// <summary>
/// Thrown when a device answers a request with a well-formed reply that does not fit it, such as one with the wrong
/// number of data bytes, the wrong function code or the wrong unit. The connection is still in step and stays usable;
/// the client source reconnects nevertheless, like after a lost connection.
/// </summary>
public sealed class ModbusProtocolException : IOException
{
    internal ModbusProtocolException(string message)
        : base(message)
    {
    }
}
