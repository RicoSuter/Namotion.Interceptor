namespace Namotion.Matter.Tests.Server;

/// <summary>
/// A fact that needs a send over a Unix domain socket to block once the server stops reading. Linux and macOS give the
/// socket a small fixed send buffer; Windows accepts a far larger send, so there the send completes and nothing blocks.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class UnixSocketBufferFactAttribute : FactAttribute
{
    public UnixSocketBufferFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Windows buffers a Unix domain socket send far beyond the request, so the send does not block.";
        }
    }
}
