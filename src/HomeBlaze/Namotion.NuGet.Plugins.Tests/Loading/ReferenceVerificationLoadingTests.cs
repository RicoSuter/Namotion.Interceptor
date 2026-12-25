using System.IO.Compression;
using System.Runtime.Loader;
using Microsoft.Extensions.Hosting;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public class ReferenceVerificationLoadingTests : IClassFixture<ReferenceVerificationFixture>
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

    private const string HostPackageName = "VerifierHostPackage";

    private const string HostPackageSource = """
        namespace VerifierHostPackage
        {
            public static class Marker { }
        }
        """;

    private const string FrameworkPluginName = "VerifierFrameworkPlugin";

    private const string FrameworkPluginSource = """
        namespace VerifierFrameworkPlugin
        {
            public static class Entry
            {
                public static System.Type HostedServiceType => typeof(Microsoft.Extensions.Hosting.IHostedService);
            }
        }
        """;

    private readonly ReferenceVerificationFixture _fixture;
    private readonly string _feedDirectory;
    private readonly string _cacheDirectory;

    public ReferenceVerificationLoadingTests(ReferenceVerificationFixture fixture)
    {
        _fixture = fixture;
        _feedDirectory = fixture.CreateDirectory();
        _cacheDirectory = fixture.CreateDirectory();

        // Version 2 of the host is a package the plugin depends on, so it only ever loads into the plugin's context.
        Pack(ReferenceVerificationFixture.HostAssemblyName, "2.0.0", _fixture.HostVersion2Path);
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
        Assert.Empty(loader.GetTypes(type => type.Assembly.GetName().Name == ReferenceVerificationFixture.PluginAssemblyName));
        Assert.DoesNotContain(AssemblyLoadContext.All, context => context.Name == ReferenceVerificationFixture.PluginAssemblyName);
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

    [Fact]
    public async Task WhenAPluginIsLoaded_ThenPackageDirectoriesPointToTheUnpackedPackages()
    {
        // Arrange
        // The plugin's manifest declares the package a host dependency, so it loads into the default context.
        Pack(HostPackageName, "1.0.0", _fixture.CompileAssembly(HostPackageName, HostPackageSource));
        var thinPluginPath = _fixture.CompileAssembly(ThinPluginName, ThinPluginSource, _fixture.PluginPath);
        Pack(ThinPluginName, "1.0.0", thinPluginPath,
            (ReferenceVerificationFixture.PluginAssemblyName, "1.0.0"),
            (HostPackageName, "1.0.0"));
        using (var archive = ZipFile.Open(Path.Combine(_feedDirectory, $"{ThinPluginName}.1.0.0.nupkg"), ZipArchiveMode.Update))
        using (var writer = new StreamWriter(archive.CreateEntry("plugin.json").Open()))
        {
            writer.Write($$"""{ "schemaVersion": 1, "hostDependencies": ["{{HostPackageName}}"] }""");
        }

        using var loader = new NuGetPluginLoader(CreateOptions(verifyReferences: false));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(ThinPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.True(HoldsNuspec(plugin.PackageDirectory, ThinPluginName));

        var privateDependency = Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == ReferenceVerificationFixture.PluginAssemblyName);
        Assert.Equal(NuGetDependencyClassification.Isolated, privateDependency.Classification);
        Assert.True(HoldsNuspec(privateDependency.PackageDirectory, ReferenceVerificationFixture.PluginAssemblyName));

        var hostDependency = Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == HostPackageName);
        Assert.Equal(NuGetDependencyClassification.Host, hostDependency.Classification);
        Assert.Null(hostDependency.PackageDirectory);

        static bool HoldsNuspec(string? directory, string packageName) =>
            directory is not null && Directory.EnumerateFiles(directory, "*.nuspec").Any(file =>
                string.Equals(Path.GetFileName(file), packageName + ".nuspec", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task WhenAPluginDependsOnAPackageOfTheSharedFramework_ThenItLoadsWithoutTheFeedHoldingThePackage()
    {
        // Arrange
        var frameworkAssembly = typeof(IHostedService).Assembly;
        var pluginPath = _fixture.CompileAssembly(FrameworkPluginName, FrameworkPluginSource,
            Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll"),
            frameworkAssembly.Location);
        Pack(FrameworkPluginName, "1.0.0", pluginPath,
            (frameworkAssembly.GetName().Name!, $"{frameworkAssembly.GetName().Version!.Major}.0.0"));

        using var loader = new NuGetPluginLoader(CreateOptions(verifyReferences: true));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(FrameworkPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        var plugin = Assert.Single(result.LoadedPlugins);
        var entryType = Assert.Single(plugin.Assemblies).GetType("VerifierFrameworkPlugin.Entry")!;
        Assert.Same(typeof(IHostedService), entryType.GetProperty("HostedServiceType")!.GetValue(null));
    }

    private NuGetPluginLoaderOptions CreateOptions(bool verifyReferences)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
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
