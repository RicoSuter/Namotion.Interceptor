using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Namotion.ZWave.Transport.Unix;

/// <summary>
/// Owns a file descriptor on Linux or macOS; -1, which a failed system call returns, is invalid.
/// </summary>
internal sealed partial class UnixHandle : SafeHandleMinusOneIsInvalid
{
    public UnixHandle(int descriptor)
        : base(ownsHandle: true)
    {
        Descriptor = descriptor;
        SetHandle(descriptor);
    }

    /// <summary>The number of the descriptor, which names another file once this handle is closed.</summary>
    public int Descriptor { get; }

    protected override bool ReleaseHandle() => Close(Descriptor) == 0;

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int Close(int descriptor);
}
