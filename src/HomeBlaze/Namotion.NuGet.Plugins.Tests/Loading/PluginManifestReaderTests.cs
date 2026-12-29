using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public class PluginManifestReaderTests : IDisposable
{
    private readonly List<string> _tempDirectories = [];

    [Fact]
    public void WhenPluginJsonExists_ThenReturnsManifest()
    {
        // Arrange
        var directory = CreateExtractedPackageWithPluginJson("""
            { "schemaVersion": 1, "hostDependencies": ["MyCompany.Abstractions"] }
            """);

        // Act
        var manifest = PluginManifestReader.Read(directory);

        // Assert
        Assert.NotNull(manifest);
        Assert.Equal(1, manifest.Value.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public void WhenPluginJsonMissing_ThenReturnsNull()
    {
        // Arrange
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        _tempDirectories.Add(directory);

        // Act
        var manifest = PluginManifestReader.Read(directory);

        // Assert
        Assert.Null(manifest);
    }

    [Fact]
    public void WhenPluginJsonHasHostDependencies_ThenGetHostDependenciesReturnsThem()
    {
        // Arrange
        var directory = CreateExtractedPackageWithPluginJson("""
            { "schemaVersion": 1, "hostDependencies": ["Pkg.A", "Pkg.B"] }
            """);

        // Act
        var manifest = PluginManifestReader.Read(directory);
        var hostDependencies = PluginManifestReader.GetHostDependencies(manifest);

        // Assert
        Assert.Equal(["Pkg.A", "Pkg.B"], hostDependencies);
    }

    [Fact]
    public void WhenPluginJsonHasNoHostDependencies_ThenGetHostDependenciesReturnsEmpty()
    {
        // Arrange
        var directory = CreateExtractedPackageWithPluginJson("""
            { "schemaVersion": 1, "customField": "value" }
            """);

        // Act
        var manifest = PluginManifestReader.Read(directory);
        var hostDependencies = PluginManifestReader.GetHostDependencies(manifest);

        // Assert
        Assert.Empty(hostDependencies);
    }

    [Theory]
    [InlineData("not valid json {{{")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    public void WhenPluginJsonIsNoJsonObject_ThenReturnsNull(string json)
    {
        // Arrange
        var directory = CreateExtractedPackageWithPluginJson(json);

        // Act
        var manifest = PluginManifestReader.Read(directory);

        // Assert
        Assert.Null(manifest);
    }

    private string CreateExtractedPackageWithPluginJson(string json)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "plugin.json"), json);
        _tempDirectories.Add(directory);
        return directory;
    }

    public void Dispose()
    {
        foreach (var directory in _tempDirectories)
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
