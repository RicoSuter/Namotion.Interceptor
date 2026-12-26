using System.Reflection;
using System.Runtime.Loader;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

/// <summary>
/// Loads external host packages that the host does not contain. A test that loads a package's assembly
/// into the default context uses a package name of its own, because the assembly and its version stay
/// loaded for the rest of the test process.
/// </summary>
public class SharedHostPackageLoadingTests : IClassFixture<ReferenceVerificationFixture>
{
    private const string FirstPluginName = "SharedLoadingPluginA";

    private const string SecondPluginName = "SharedLoadingPluginB";

    private const string LaterCallPackageName = "SharedLoadingLaterCallContracts";

    private readonly ReferenceVerificationFixture _fixture;
    private readonly string _feedDirectory;
    private readonly string _cacheDirectory;

    public SharedHostPackageLoadingTests(ReferenceVerificationFixture fixture)
    {
        _fixture = fixture;
        _feedDirectory = fixture.CreateDirectory();
        _cacheDirectory = fixture.CreateDirectory();
    }

    [Fact]
    public async Task WhenAPredicateMatchesAPackageTheHostDoesNotContain_ThenItIsDownloadedAndItsTypesAreSharedAcrossPlugins()
    {
        // Arrange
        const string contractsName = "SharedLoadingPredicateContracts";
        var contractsPath = _fixture.CompileAssembly(contractsName, $$"""
            namespace {{contractsName}}
            {
                public interface IContract { }
            }
            """);
        WritePluginImplementingContract(FirstPluginName, contractsName, contractsPath);
        WritePluginImplementingContract(SecondPluginName, contractsName, contractsPath);
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", contractsPath);
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(FirstPluginName, "1.0.0"), new NuGetPluginReference(SecondPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        var contractType = AssemblyLoadContext.Default
            .LoadFromAssemblyName(new AssemblyName(contractsName))
            .GetType($"{contractsName}.IContract");
        Assert.NotNull(contractType);
        Assert.All(result.LoadedPlugins, plugin =>
        {
            var implementation = Assert.Single(plugin.GetTypes(type => type.Name == "Implementation"));
            Assert.Same(contractType, Assert.Single(implementation.GetInterfaces()));
        });
    }

    [Fact]
    public async Task WhenPluginsRequireOverlappingRangesOfASharedPackage_ThenTheHighestVersionInTheCommonRangeLoads()
    {
        // Arrange
        const string contractsName = "SharedLoadingRangeContracts";
        WriteContractsPackage(contractsName, "1.6.0");
        WriteContractsPackage(contractsName, "2.1.0");
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (contractsName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.AddFile(_feedDirectory, FirstPluginName, "1.0.0", "plugin.json",
            $$"""{ "hostDependencies": ["{{contractsName}}"] }""");
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (contractsName, "[1.5.0, )"));
        using var loader = new NuGetPluginLoader(CreateOptions(sharedPackageName: null));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(FirstPluginName, "1.0.0"), new NuGetPluginReference(SecondPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.Equal(2, result.LoadedPlugins.Count);
        var loadedAssembly = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(contractsName));
        Assert.Equal(new Version(1, 6, 0, 0), loadedAssembly.GetName().Version);
    }

    [Fact]
    public async Task WhenALaterCallRequiresARangeThatExcludesTheLoadedVersion_ThenThePluginFailsWithTheLoadedVersion()
    {
        // Arrange
        WriteLaterCallPackages();
        using var loader = new NuGetPluginLoader(CreateOptions(LaterCallPackageName));
        await LoadFirstPluginAsync(loader);

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(SecondPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        AssertFailsWithTheLoadedVersion(result);
    }

    [Fact]
    public async Task WhenAnotherLoaderLoadedAVersionALaterPluginExcludes_ThenThePluginFailsWithTheLoadedVersion()
    {
        // Arrange
        WriteLaterCallPackages();
        using var firstLoader = new NuGetPluginLoader(CreateOptions(LaterCallPackageName));
        await LoadFirstPluginAsync(firstLoader);
        using var secondLoader = new NuGetPluginLoader(CreateOptions(LaterCallPackageName));

        // Act
        var result = await secondLoader.LoadPluginsAsync([new NuGetPluginReference(SecondPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        AssertFailsWithTheLoadedVersion(result);
    }

    [Fact]
    public async Task WhenALaterCallRequiresARangeThatIncludesTheLoadedVersion_ThenThePluginReusesIt()
    {
        // Arrange
        const string thirdPluginName = "SharedLoadingPluginC";
        WriteLaterCallPackages();
        TestPackageWriter.Write(_feedDirectory, thirdPluginName, "1.0.0", null, (LaterCallPackageName, "[1.5.0, )"));
        using var loader = new NuGetPluginLoader(CreateOptions(LaterCallPackageName));
        await LoadFirstPluginAsync(loader);

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(thirdPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        var dependency = Assert.Single(Assert.Single(result.LoadedPlugins).Dependencies, dependency => dependency.PackageName == LaterCallPackageName);
        Assert.Equal("1.6.0", dependency.Version);
        Assert.Equal(NuGetDependencyClassification.Host, dependency.Classification);
        Assert.Null(new PackageExtractor(_cacheDirectory).GetCachedPackagePath(LaterCallPackageName, "2.1.0"));
    }

    [Fact]
    public async Task WhenTheLoaderIsDisposedBeforeTheSharedAssemblyLoads_ThenALaterLoaderLoadsAnotherVersion()
    {
        // Arrange
        WriteLaterCallPackages();
        using (var firstLoader = new NuGetPluginLoader(CreateOptions(LaterCallPackageName)))
        {
            await LoadFirstPluginAsync(firstLoader);
        }

        using var secondLoader = new NuGetPluginLoader(CreateOptions(LaterCallPackageName));

        // Act
        var result = await secondLoader.LoadPluginsAsync([new NuGetPluginReference(SecondPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    [Fact]
    public async Task WhenTheSharedAssemblyLoadedBeforeTheLoaderIsDisposed_ThenALaterLoaderKeepsItsVersion()
    {
        // Arrange
        const string contractsName = "SharedLoadingKeptContracts";
        WriteContractsPackage(contractsName, "1.6.0");
        WriteContractsPackage(contractsName, "2.1.0");
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (contractsName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (contractsName, "[2.0.0, )"));
        using (var firstLoader = new NuGetPluginLoader(CreateOptions(contractsName)))
        {
            await LoadFirstPluginAsync(firstLoader);
            AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(contractsName));
        }

        using var secondLoader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var result = await secondLoader.LoadPluginsAsync([new NuGetPluginReference(SecondPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        AssertFailsWithTheLoadedVersion(result, contractsName);
    }

    private static void AssertFailsWithTheLoadedVersion(NuGetPluginLoadResult result, string packageName = LaterCallPackageName)
    {
        Assert.Empty(result.LoadedPlugins);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(SecondPluginName, failure.PackageName);
        Assert.Equal(
            $"Host-shared package version conflicts: {packageName}: '{SecondPluginName}' requires [2.0.0, ) but 1.6.0 is already loaded",
            failure.Reason);
        var conflict = Assert.IsType<NuGetPluginHostConflict>(Assert.Single(failure.Conflicts!));
        Assert.Equal(new NuGetPluginHostConflict(packageName, "[2.0.0, )", "1.6.0", SecondPluginName), conflict);
    }

    private async Task LoadFirstPluginAsync(NuGetPluginLoader loader)
    {
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(FirstPluginName, "1.0.0")], CancellationToken.None);
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    /// <summary>
    /// Writes the shared package without an assembly, so no test loads it into the default context.
    /// </summary>
    private void WriteLaterCallPackages()
    {
        TestPackageWriter.Write(_feedDirectory, LaterCallPackageName, "1.6.0", null);
        TestPackageWriter.Write(_feedDirectory, LaterCallPackageName, "2.1.0", null);
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (LaterCallPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (LaterCallPackageName, "[2.0.0, )"));
    }

    private void WriteContractsPackage(string contractsName, string version)
    {
        var path = _fixture.CompileAssembly(contractsName, $"""[assembly: System.Reflection.AssemblyVersion("{version}.0")]""");
        TestPackageWriter.Write(_feedDirectory, contractsName, version, path);
    }

    private void WritePluginImplementingContract(string pluginName, string contractsName, string contractsPath)
    {
        var pluginPath = _fixture.CompileAssembly(pluginName, $$"""
            namespace {{pluginName}}
            {
                public class Implementation : {{contractsName}}.IContract { }
            }
            """, contractsPath);
        TestPackageWriter.Write(_feedDirectory, pluginName, "1.0.0", pluginPath, (contractsName, "[1.0.0, )"));
    }

    private NuGetPluginLoaderOptions CreateOptions(string? sharedPackageName)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
            IsHostPackage = sharedPackageName is null ? null : name => name == sharedPackageName,
        };
    }
}
