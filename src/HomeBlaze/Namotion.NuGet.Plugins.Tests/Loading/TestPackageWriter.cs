using System.IO.Compression;

namespace Namotion.NuGet.Plugins.Tests.Loading;

/// <summary>
/// Writes minimal NuGet packages into a folder feed.
/// </summary>
internal static class TestPackageWriter
{
    /// <summary>
    /// Gets the folder name of the framework the tests run on, such as net10.0, for which the loader resolves packages.
    /// </summary>
    // Not read from the loader's internal PackageExtractor, because other test projects compile this file too.
    public static string CurrentFramework { get; } = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    /// <summary>
    /// Gets the folder name of the next major framework, which the tests' runtime cannot load.
    /// </summary>
    public static string NextFramework { get; } = $"net{Environment.Version.Major + 1}.0";

    /// <summary>
    /// Writes a package for <see cref="CurrentFramework"/> with the given dependencies, which are version ranges in nuspec syntax, and an optional assembly.
    /// </summary>
    public static void Write(
        string feedDirectory,
        string packageName,
        string version,
        string? assemblyPath,
        params (string PackageName, string Version)[] dependencies)
        => Write(feedDirectory, packageName, version, assemblyPath, CurrentFramework, dependencies);

    /// <summary>
    /// Writes a package for the given target framework.
    /// </summary>
    public static void Write(
        string feedDirectory,
        string packageName,
        string version,
        string? assemblyPath,
        string targetFramework,
        params (string PackageName, string Version)[] dependencies)
    {
        var dependencyElements = string.Concat(dependencies.Select(dependency =>
            $"""<dependency id="{dependency.PackageName}" version="{dependency.Version}" />"""));

        using var archive = ZipFile.Open(Path.Combine(feedDirectory, $"{packageName}.{version}.nupkg"), ZipArchiveMode.Create);

        var nuspecEntry = archive.CreateEntry($"{packageName}.nuspec");
        using (var writer = new StreamWriter(nuspecEntry.Open()))
        {
            writer.Write($"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                  <metadata>
                    <id>{packageName}</id>
                    <version>{version}</version>
                    <authors>Test</authors>
                    <description>Test package.</description>
                    <dependencies>
                      <group targetFramework="{targetFramework}">{dependencyElements}</group>
                    </dependencies>
                  </metadata>
                </package>
                """);
        }

        if (assemblyPath is not null)
        {
            archive.CreateEntryFromFile(assemblyPath, $"lib/{targetFramework}/{Path.GetFileName(assemblyPath)}");
        }
    }

    /// <summary>
    /// Adds an assembly for <see cref="CurrentFramework"/> to a package that <c>Write</c> wrote.
    /// </summary>
    public static void AddAssembly(string feedDirectory, string packageName, string version, string assemblyPath)
    {
        using var archive = ZipFile.Open(Path.Combine(feedDirectory, $"{packageName}.{version}.nupkg"), ZipArchiveMode.Update);
        archive.CreateEntryFromFile(assemblyPath, $"lib/{CurrentFramework}/{Path.GetFileName(assemblyPath)}");
    }

    /// <summary>
    /// Adds a file to a package that <c>Write</c> wrote.
    /// </summary>
    public static void AddFile(string feedDirectory, string packageName, string version, string entryName, string content)
    {
        using var archive = ZipFile.Open(Path.Combine(feedDirectory, $"{packageName}.{version}.nupkg"), ZipArchiveMode.Update);
        using var writer = new StreamWriter(archive.CreateEntry(entryName).Open());
        writer.Write(content);
    }
}
