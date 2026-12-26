using System.IO.Ports;
using Namotion.ZWave.Transport.Unix;

namespace Namotion.ZWave.Transport;

/// <summary>
/// Connects to a controller on a serial port, such as a USB stick, at 115200 baud, 8 data bits, no parity, 1 stop bit,
/// and asserts DTR and RTS once the port is open, where the port has these lines.
/// </summary>
public sealed class SerialTransport : IZWaveTransport
{
    private const int BaudRate = 115200;

    public SerialTransport(string portName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);
        PortName = portName;
    }

    /// <summary>
    /// The name of the serial port, such as <c>/dev/serial/by-id/usb-0658_0200-if00</c> or <c>COM3</c>. On Linux, a
    /// <c>/dev/serial/by-id/</c> path is recommended: it stays the same, while a <c>/dev/ttyACM0</c> can be renumbered
    /// when the stick re-enumerates on USB.
    /// </summary>
    public string PortName { get; }

    /// <summary>
    /// Returns the serial port, such as "serial port /dev/ttyACM0".
    /// </summary>
    public override string ToString() => $"serial port {PortName}";

    public ValueTask<Stream> OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // SerialPort polls the port every millisecond on Linux and macOS while a read is pending, also in .NET 11. Remove the
        // Unix folder and its use here once https://github.com/dotnet/runtime/issues/2379 is fixed, which
        // https://github.com/dotnet/runtime/pull/134854 works on.
        //
        // SerialPort configures the port and lets nobody open it afterwards, so the own handle opens first. When that
        // fails, SerialPort fails as well and reports why.
        var ownPort = OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? UnixSerialPort.Open(PortName) : null;
        var port = new SerialPort(PortName, BaudRate, Parity.None, 8, StopBits.One);
        try
        {
            port.Open();

            // Some USB serial adapters only pass data while DTR and RTS are asserted.
            try
            {
                port.DtrEnable = true;
                port.RtsEnable = true;
            }
            catch (IOException)
            {
                // A port without modem-control lines, such as a pseudo-terminal of socat, rejects them and needs neither.
            }

            if (ownPort is null or { IsInvalid: true })
            {
                return ValueTask.FromResult<Stream>(new SerialPortStream(port));
            }

            // The configuration and the asserted lines stay while any handle of the port is open.
            port.Dispose();
            return ValueTask.FromResult<Stream>(new UnixSerialStream(PortName, ownPort));
        }
        catch
        {
            ownPort?.Dispose();
            port.Dispose();
            throw;
        }
    }
}
