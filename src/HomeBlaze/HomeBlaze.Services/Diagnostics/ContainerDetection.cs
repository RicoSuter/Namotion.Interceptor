namespace HomeBlaze.Services.Diagnostics;

/// <summary>
/// Detects whether the process runs in a container.
/// </summary>
public static class ContainerDetection
{
    public static bool IsContainer()
    {
        return string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase) ||
               File.Exists("/.dockerenv") ||
               File.Exists("/run/.containerenv");
    }
}
