using System.Collections.Immutable;
using System.Globalization;
using System.IO.Ports;

namespace Namotion.Devices.ZWave;

/// <summary>Lists the serial ports a Z-Wave stick may be on, for a setup form.</summary>
public static class ZWaveSerialPorts
{
    private const string ByIdDirectory = "/dev/serial/by-id";
    private const string LegacySerialPortPrefix = "/dev/ttyS";

    private static readonly StringComparer PortNameComparer = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering);

    /// <summary>
    /// Gets the serial ports: on Linux the stable <c>/dev/serial/by-id/...</c> paths first, which survive replugging, then
    /// the other ports without the legacy <c>/dev/ttyS*</c> ports; on Windows the COM ports. Ports are sorted by their number,
    /// so COM3 comes before COM10. Empty when none can be read.
    /// Lists the ports only and opens none.
    /// </summary>
    public static ImmutableArray<string> GetPortNames()
    {
        string[] byIdPaths = [];
        if (!OperatingSystem.IsWindows() && Directory.Exists(ByIdDirectory))
        {
            try
            {
                byIdPaths = Directory.GetFiles(ByIdDirectory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Without the stable paths the setup still lists the plain ports.
            }
        }

        string[] portNames;
        try
        {
            portNames = SerialPort.GetPortNames();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            portNames = [];
        }

        return Order(byIdPaths, portNames);
    }

    internal static ImmutableArray<string> Order(IEnumerable<string> byIdPaths, IEnumerable<string> portNames) =>
    [
        .. byIdPaths.Order(StringComparer.Ordinal),
        .. portNames
            .Where(portName => !portName.StartsWith(LegacySerialPortPrefix, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Order(PortNameComparer)
    ];
}
