namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// The documentation page that a home owner copies the configuration from.
/// </summary>
internal static class UserPage
{
    public static async Task<string> ReadAsync()
    {
        var path = Path.Combine(FindRepositoryRoot(), "src", "HomeBlaze", "HomeBlaze.Energy", "Docs", "energy-manager.md");
        return (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n");
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "Namotion.Interceptor.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found.");
    }
}
