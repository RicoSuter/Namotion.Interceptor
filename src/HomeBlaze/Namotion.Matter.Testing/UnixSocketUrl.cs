namespace Namotion.Matter.Testing;

/// <summary>Creates the <c>unix:///path</c> server URL of a socket path, such as one in a temporary directory.</summary>
public static class UnixSocketUrl
{
    /// <summary>Creates the URL of an absolute Unix socket path; characters a URL reads as an escape, query or fragment are escaped.</summary>
    public static Uri FromPath(string socketPath) => new("unix://" + socketPath
        .Replace("%", "%25", StringComparison.Ordinal)
        .Replace("?", "%3F", StringComparison.Ordinal)
        .Replace("#", "%23", StringComparison.Ordinal));
}
