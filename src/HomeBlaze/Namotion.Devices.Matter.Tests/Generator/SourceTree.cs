namespace Namotion.Devices.Matter.Tests.Generator;

/// <summary>Locates the repository's src directory from the test output directory.</summary>
internal static class SourceTree
{
    /// <summary>Gets the src directory, the one holding <c>Namotion.Interceptor.slnx</c>.</summary>
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Namotion.Interceptor.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The src directory with Namotion.Interceptor.slnx was not found.");
    }
}
