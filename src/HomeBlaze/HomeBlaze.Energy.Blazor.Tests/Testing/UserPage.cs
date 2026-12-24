namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>The documentation of the energy manager that a home owner reads.</summary>
internal static class UserPage
{
    public static string Read() => File.ReadAllText(Path.Combine(FindDirectory(), "energy-manager.md")).ReplaceLineEndings("\n");

    /// <summary>Finds the folder of the page, in which its pictures are as well.</summary>
    public static string FindDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "src", "Namotion.Interceptor.slnx")))
        {
            directory = directory.Parent ?? throw new InvalidOperationException("The repository root was not found.");
        }

        return Path.Combine(directory.FullName, "src", "HomeBlaze", "HomeBlaze.Energy", "Docs");
    }
}
