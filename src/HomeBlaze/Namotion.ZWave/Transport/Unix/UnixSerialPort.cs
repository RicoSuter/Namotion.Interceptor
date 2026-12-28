using System.Runtime.InteropServices;

namespace Namotion.ZWave.Transport.Unix;

/// <summary>
/// The system calls of <see cref="UnixSerialStream"/>, with the constants of macOS and of the architectures .NET supports on Linux.
/// </summary>
internal static partial class UnixSerialPort
{
    // EINTR, and EAGAIN.
    private const int InterruptedError = 4;
    private static readonly int WouldBlockError = OperatingSystem.IsMacOS() ? 35 : 11;

    // POLLIN, and POLLERR, POLLHUP and POLLNVAL.
    private const short ReadableEvent = 0x1;
    private const short FailureEvents = 0x8 | 0x10 | 0x20;

    // O_RDWR, O_NOCTTY, O_NONBLOCK and O_CLOEXEC.
    private static readonly int OpenFlags = OperatingSystem.IsMacOS()
        ? 0x2 | 0x20000 | 0x4 | 0x1000000
        : 0x2 | 0x100 | 0x800 | 0x80000;

    // TIOCEXCL and TIOCNXCL.
    private static readonly nuint SetExclusiveRequest = OperatingSystem.IsMacOS() ? 0x2000740Du : 0x540Cu;
    private static readonly nuint ClearExclusiveRequest = OperatingSystem.IsMacOS() ? 0x2000740Eu : 0x540Du;

    /// <summary>Opens a port for reading and writing without blocking; the handle is invalid when that fails.</summary>
    public static UnixHandle Open(string portName)
    {
        int descriptor;
        do
        {
            descriptor = Open(portName, OpenFlags);
        }
        while (descriptor < 0 && Marshal.GetLastPInvokeError() == InterruptedError);

        return new UnixHandle(descriptor);
    }

    /// <summary>Lets every further attempt to open the port fail, except one of a privileged process.</summary>
    public static void SetExclusive(UnixHandle port) => _ = Control(port, SetExclusiveRequest);

    /// <summary>Reverts <see cref="SetExclusive"/>, which some devices keep after the port is closed.</summary>
    public static void ClearExclusive(UnixHandle port) => _ = Control(port, ClearExclusiveRequest);

    /// <summary>Creates a pipe; its receiver is readable once <see cref="Signal"/> was called with its sender.</summary>
    public static (UnixHandle Receiver, UnixHandle Sender) CreateSignal()
    {
        Span<int> descriptors = stackalloc int[2];
        return CreatePipe(ref MemoryMarshal.GetReference(descriptors)) == 0
            ? (new UnixHandle(descriptors[0]), new UnixHandle(descriptors[1]))
            : throw CreateException("Creating the signal that stops a serial port failed");
    }

    public static void Signal(UnixHandle sender) => _ = Write(sender, [1]);

    public static nint Read(UnixHandle port, Span<byte> buffer) =>
        Read(port, ref MemoryMarshal.GetReference(buffer), (nuint)buffer.Length);

    public static nint Write(UnixHandle port, ReadOnlySpan<byte> buffer) =>
        Write(port, in MemoryMarshal.GetReference(buffer), (nuint)buffer.Length);

    /// <summary>Waits without a timeout until one of the handles has an event; negative when that fails.</summary>
    public static int Wait(Span<PollDescriptor> descriptors) =>
        Poll(ref MemoryMarshal.GetReference(descriptors), (nuint)descriptors.Length, -1);

    /// <summary>Whether the last failed call only has to be repeated, at once or when the port is ready.</summary>
    public static bool IsTransientError()
    {
        var error = Marshal.GetLastPInvokeError();
        return error == InterruptedError || error == WouldBlockError;
    }

    /// <summary>Creates the exception of the last failed call.</summary>
    public static IOException CreateException(string message) =>
        new($"{message}: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "pipe", SetLastError = true)]
    private static partial int CreatePipe(ref int descriptors);

    [LibraryImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static partial int Control(UnixHandle port, nuint request);

    [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
    private static partial nint Read(UnixHandle port, ref byte buffer, nuint count);

    [LibraryImport("libc", EntryPoint = "write", SetLastError = true)]
    private static partial nint Write(UnixHandle port, in byte buffer, nuint count);

    [LibraryImport("libc", EntryPoint = "poll", SetLastError = true)]
    private static partial int Poll(ref PollDescriptor descriptors, nuint count, int timeout);

    /// <summary>The native <c>struct pollfd</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PollDescriptor(UnixHandle handle)
    {
        private readonly int _descriptor = handle.Descriptor;
        private readonly short _events = ReadableEvent;
        private readonly short _returnedEvents;

        public readonly bool HasEvent => _returnedEvents != 0;

        public readonly bool HasFailed => (_returnedEvents & FailureEvents) != 0;
    }
}
