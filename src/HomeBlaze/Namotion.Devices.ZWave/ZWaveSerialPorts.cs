using System.Collections.Immutable;
using System.IO.Ports;

namespace Namotion.Devices.ZWave;

/// <summary>Lists the serial ports a Z-Wave stick may be on, for a setup form.</summary>
public static class ZWaveSerialPorts
{
    private const string ByIdDirectory = "/dev/serial/by-id";
    private const string LegacySerialPortPrefix = "/dev/ttyS";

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
            .Order(PortNameComparer.Instance)
    ];

    // Orders by the name without its trailing number, then by that number, so that COM3 comes before COM10.
    private sealed class PortNameComparer : IComparer<string>
    {
        public static readonly PortNameComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (x is null || y is null)
            {
                return string.CompareOrdinal(x, y);
            }

            var xPrefixLength = GetPrefixLength(x);
            var yPrefixLength = GetPrefixLength(y);
            var result = x.AsSpan(0, xPrefixLength).SequenceCompareTo(y.AsSpan(0, yPrefixLength));
            if (result != 0)
            {
                return result;
            }

            // Port numbers have no leading zeros, so the shorter number is the smaller one.
            result = (x.Length - xPrefixLength).CompareTo(y.Length - yPrefixLength);
            return result != 0 ? result : string.CompareOrdinal(x, y);
        }

        private static int GetPrefixLength(string portName)
        {
            var length = portName.Length;
            while (length > 0 && char.IsAsciiDigit(portName[length - 1]))
            {
                length--;
            }

            return length;
        }
    }
}
