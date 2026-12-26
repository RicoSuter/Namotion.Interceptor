using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Namotion.ZWave.Tests.Testing;

/// <summary>
/// A pseudo-terminal in the place of a serial port, on Linux and macOS only: a transport opens <see cref="DeviceName"/>, and the
/// test plays the controller on <see cref="ControllerSide"/>.
/// </summary>
internal sealed class PseudoTerminal : IDisposable
{
    // Kept open, as a pseudo-terminal without an open device side reports a hangup to the controller side.
    private readonly SafeFileHandle _deviceSide;

    public PseudoTerminal()
    {
        if (OpenPseudoTerminal(out var controllerSide, out var deviceSide, 0, 0, 0) != 0)
        {
            throw new InvalidOperationException($"openpty failed with error {Marshal.GetLastPInvokeError()}.");
        }

        _deviceSide = new SafeFileHandle(deviceSide, ownsHandle: true);
        ControllerSide = new FileStream(new SafeFileHandle(controllerSide, ownsHandle: true), FileAccess.ReadWrite, bufferSize: 0);
        DeviceName = Marshal.PtrToStringUTF8(GetDeviceName(controllerSide))!;
    }

    public string DeviceName { get; }

    public FileStream ControllerSide { get; }

    /// <summary>Hangs up the port, as unplugging a USB stick does.</summary>
    public void Unplug() => ControllerSide.Dispose();

    public void Dispose()
    {
        ControllerSide.Dispose();
        _deviceSide.Dispose();
    }

    [DllImport("libc", EntryPoint = "openpty", SetLastError = true)]
    private static extern int OpenPseudoTerminal(out int controllerSide, out int deviceSide, nint name, nint terminalSettings, nint windowSize);

    [DllImport("libc", EntryPoint = "ptsname")]
    private static extern nint GetDeviceName(int controllerSide);
}
