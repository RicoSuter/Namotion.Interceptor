namespace Namotion.Matter.Generator;

/// <summary>Writes generated files into their checked-in directory and compares them with it, for the Matter generators and their tests.</summary>
public static class GeneratedFiles
{
    private const string FilePattern = "*.g.cs";

    /// <summary>Gets the repository's src directory, the one holding <c>Namotion.Interceptor.slnx</c>, found upwards from the application's base directory.</summary>
    /// <exception cref="InvalidOperationException">No parent directory holds <c>Namotion.Interceptor.slnx</c>.</exception>
    public static string SourceDirectory => FindSourceDirectory();

    /// <summary>Runs a generator console tool, which takes the output directory as its only argument.</summary>
    /// <param name="args">The command line arguments.</param>
    /// <param name="toolName">The tool name shown in the usage text.</param>
    /// <param name="generate">Generates every file, keyed by file name.</param>
    /// <returns>The exit code.</returns>
    public static async Task<int> RunAsync(string[] args, string toolName, Func<IReadOnlyDictionary<string, string>> generate)
    {
        if (args.Length != 1)
        {
            await Console.Error.WriteLineAsync($"Usage: {toolName} <output directory>");
            return 1;
        }

        var outputDirectory = Path.GetFullPath(args[0]);
        var files = generate();
        await WriteAsync(outputDirectory, files);
        await Console.Out.WriteLineAsync($"Generated {files.Count} files into {outputDirectory}.");
        return 0;
    }

    /// <summary>Writes the files into a directory and deletes the generated files there that are no longer generated.</summary>
    private static async Task WriteAsync(string directory, IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(directory);
        foreach (var stalePath in Directory.EnumerateFiles(directory, FilePattern).Where(path => !files.ContainsKey(Path.GetFileName(path))).ToArray())
        {
            File.Delete(stalePath);
        }

        foreach (var (fileName, content) in files)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, fileName), content);
        }
    }

    /// <summary>Gets the names of the files that are missing from a directory, differ from it ignoring line endings, or are there but no longer generated.</summary>
    public static IReadOnlyList<string> FindOutdated(string directory, IReadOnlyDictionary<string, string> files)
    {
        var outdated = Directory.EnumerateFiles(directory, FilePattern)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(fileName => !files.ContainsKey(fileName))
            .ToList();

        foreach (var (fileName, content) in files)
        {
            var path = Path.Combine(directory, fileName);
            if (!File.Exists(path) || Normalize(File.ReadAllText(path)) != Normalize(content))
            {
                outdated.Add(fileName);
            }
        }

        outdated.Sort(StringComparer.Ordinal);
        return outdated;
    }

    private static string FindSourceDirectory()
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

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
