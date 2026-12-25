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
        TestPackageWriter.Write(_feedDirectory, packageName, version, assemblyPath, dependencies);
    }
}
