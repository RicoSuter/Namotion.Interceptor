namespace Namotion.Devices.Matter.Tests;

/// <summary>A fact that connects over a Unix domain socket, skipped on Windows, where socket URLs are a configuration error.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Socket URLs are a configuration error on Windows, where matterjs-server does not run.";
        }
    }
}
