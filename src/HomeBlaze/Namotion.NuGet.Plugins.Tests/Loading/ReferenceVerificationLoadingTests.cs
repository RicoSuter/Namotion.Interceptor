using System.IO.Compression;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public class ReferenceVerificationLoadingTests : IClassFixture<ReferenceVerificationFixture>, IDisposable
{
    private const string ThinPluginName = "VerifierThinPlugin";

    private const string ThinPluginSource = """
        namespace VerifierThinPlugin
        {
            public static class Entry
            {
                public static void Run() => VerifierPlugin.ApiCaller.CallKept();
            }
        }
        """;

    private readonly ReferenceVerificationFixture _fixture;
    private readonly string _directory;
    private readonly string _feedDirectory;

    public ReferenceVerificationLoadingTests(ReferenceVerificationFixture fixture)
    {
        _fixture = fixture;
        _directory = Path.Combine(Path.GetTempPath(), "ReferenceVerificationLoadingTests", Guid.NewGuid().ToString("N"));
        _feedDirectory = Path.Combine(_directory, "feed");
        Directory.CreateDirectory(_feedDirectory);

        // Version 2 of the host is a package the plugin depends on, so it only ever loads into the plugin's context.
        Pack(ReferenceVerificationFixture.HostAssemblyName, "2.0.0", _fixture.GetHostPath(2));
        Pack(ReferenceVerificationFixture.PluginAssemblyName, "1.0.0", _fixture.PluginPath,
            (ReferenceVerificationFixture.HostAssemblyName, "2.0.0"));
    }

    [Fact]
    public async Task WhenAPluginReferencesAMissingHostMember_ThenItFailsAndIsUnloaded()
    {
        // Arrange
        using var loader = new NuGetPluginLoader(CreateOptions(verifyReferences: true));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(ReferenceVerificationFixture.PluginAssemblyName, "1.0.0")],
            CancellationToken.None);

        // Assert
        var failure = Assert.Single(result.Failures);
        Assert.Equal(ReferenceVerificationFixture.PluginAssemblyName, failure.PackageName);
        Assert.StartsWith("References of the plugin do not resolve: ", failure.Reason);
        Assert.Contains("Removed", failure.Reason);
        Assert.Empty(result.LoadedPlugins);
        Assert.Empty(loader.LoadedPlugins);
        Assert.Empty(loader.GetTypes(type => type.Namespace == ReferenceVerificationFixture.PluginAssemblyName));
    }

    [Fact]
    public async Task WhenVerificationIsOff_ThenTheSamePluginLoads()
    {
        // Arrange
        using var loader = new NuGetPluginLoader(CreateOptions(verifyReferences: false));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(ReferenceVerificationFixture.PluginAssemblyName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal(ReferenceVerificationFixture.PluginAssemblyName, plugin.PackageName);
    }

    [Fact]
    public async Task WhenAPrivateDependencyReferencesAMissingHostMember_ThenThePluginFails()
    {
        // Arrange
        var thinPluginPath = _fixture.CompileAssembly(ThinPluginName, ThinPluginSource, _fixture.PluginPath);
        Pack(ThinPluginName, "1.0.0", thinPluginPath, (ReferenceVerificationFixture.PluginAssemblyName, "1.0.0"));

        using var loader = new NuGetPluginLoader(CreateOptions(verifyReferences: true));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(ThinPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        var failure = Assert.Single(result.Failures);
        Assert.Equal(ThinPluginName, failure.PackageName);
        Assert.Contains("Removed", failure.Reason);
        Assert.Empty(result.LoadedPlugins);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort: Windows keeps loaded assemblies locked until their context is collected.
        }
    }

    private NuGetPluginLoaderOptions CreateOptions(bool verifyReferences)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = Path.Combine(_directory, "cache"),
            VerifyReferences = verifyReferences,
        };
    }

    private void Pack(string packageName, string version, string assemblyPath, params (string PackageName, string Version)[] dependencies)
    {
        var dependencyElements = string.Concat(dependencies.Select(dependency =>
            $"""<dependency id="{dependency.PackageName}" version="{dependency.Version}" />"""));

        using var archive = ZipFile.Open(Path.Combine(_feedDirectory, $"{packageName}.{version}.nupkg"), ZipArchiveMode.Create);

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
                      <group targetFramework="net10.0">{dependencyElements}</group>
                    </dependencies>
                  </metadata>
                </package>
                """);
        }

        archive.CreateEntryFromFile(assemblyPath, $"lib/net10.0/{Path.GetFileName(assemblyPath)}");
    }
}
