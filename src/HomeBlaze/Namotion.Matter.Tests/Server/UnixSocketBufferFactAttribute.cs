namespace Namotion.Matter.Tests.Server;

/// <summary>
/// A fact that needs a send over a Unix domain socket to block once the server stops reading, which Linux and macOS
/// do with their small fixed send buffer. It is skipped on Windows, where the client rejects Unix socket URLs.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class UnixSocketBufferFactAttribute : FactAttribute
{
    public UnixSocketBufferFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "The client does not support Unix socket URLs on Windows, where matterjs-server does not run.";
        }
    }
}
