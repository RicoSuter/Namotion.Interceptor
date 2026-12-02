using System.Runtime.InteropServices;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.Tests.Transport;

public class SerialTransportTests
{
    [Fact]
    public async Task WhenThePortHasNoModemControlLines_ThenItOpens()
    {
        // A pseudo-terminal, as socat creates for a network bridge, rejects DTR and RTS; it exists like this on Linux only.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        // Arrange
        if (OpenPseudoTerminal(out var controllerSide, out var deviceSide, 0, 0, 0) != 0)
        {
            throw new InvalidOperationException($"openpty failed with error {Marshal.GetLastPInvokeError()}.");
        }

        try
        {
            var deviceName = File.ResolveLinkTarget($"/proc/self/fd/{deviceSide}", returnFinalTarget: false)!.FullName;
            var transport = new SerialTransport(deviceName);

            // Act
            var exception = await Record.ExceptionAsync(async () =>
            {
                await using var stream = await transport.OpenAsync(CancellationToken.None);
            });

            // Assert
            Assert.Null(exception);
        }
        finally
        {
            _ = Close(deviceSide);
            _ = Close(controllerSide);
        }
    }

    [DllImport("libc", EntryPoint = "openpty", SetLastError = true)]
    private static extern int OpenPseudoTerminal(out int controllerSide, out int deviceSide, nint name, nint terminalSettings, nint windowSize);

    [DllImport("libc", EntryPoint = "close")]
    private static extern int Close(int fileDescriptor);
}
