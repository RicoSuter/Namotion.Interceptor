using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

public sealed class ExternalHostPackageVersionLoadingTests : IDisposable
{
    private const string FirstPluginName = "SharedCheckPluginA";

    private const string SecondPluginName = "SharedCheckPluginB";

    private const string SharedPackageName = "SharedCheckContracts";

    private readonly string _feedDirectory = CreateDirectory();
    private readonly string _cacheDirectory = CreateDirectory();

    [Fact]
    public async Task WhenPluginsRequireDisjointRangesOfAPredicateHostPackage_ThenBothFailWithTheConflict()
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (SharedPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (SharedPackageName, "[2.0.0, )"));
        WriteSharedPackages();
        using var loader = new NuGetPluginLoader(CreateOptions(isHostPackage: name => name == SharedPackageName));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(FirstPluginName, "1.0.0"), new NuGetPluginReference(SecondPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        AssertBothFailWithTheRangeConflict(result);
    }

    [Fact]
    public async Task WhenPluginsRequireOverlappingRangesOfAPredicateHostPackage_ThenBothLoadTheVersionInTheCommonRange()
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (SharedPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (SharedPackageName, "[1.5.0, )"));
        WriteSharedPackages();
        TestPackageWriter.Write(_feedDirectory, SharedPackageName, "1.6.0", null);
        using var loader = new NuGetPluginLoader(CreateOptions(isHostPackage: name => name == SharedPackageName));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(FirstPluginName, "1.0.0"), new NuGetPluginReference(SecondPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.Equal(2, result.LoadedPlugins.Count);
        Assert.All(result.LoadedPlugins, plugin =>
            Assert.Equal("1.6.0", Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == SharedPackageName).Version));
    }

    [Fact]
    public async Task WhenNoAvailableVersionLiesInTheCommonRangeOfAHostPackage_ThenBothFail()
    {
        // Arrange -- the first plugin resolves 1.0.0 and the second 2.0.0, both outside [1.5.0, 2.0.0)
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (SharedPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (SharedPackageName, "[1.5.0, )"));
        WriteSharedPackages();
        using var loader = new NuGetPluginLoader(CreateOptions(isHostPackage: name => name == SharedPackageName));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(FirstPluginName, "1.0.0"), new NuGetPluginReference(SecondPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        Assert.Equal([FirstPluginName, SecondPluginName], result.Failures.Select(failure => failure.PackageName).Order());
        Assert.All(result.Failures, failure => Assert.Equal(
            $"No version of the host-shared package '{SharedPackageName}' within [1.5.0, 2.0.0), " +
            "the range all plugins that require it accept, is available.",
            failure.Reason));
    }

    [Fact]
    public async Task WhenPluginsRequireDisjointRangesOfAPackageAManifestDeclaresShared_ThenBothFailWithTheConflict()
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (SharedPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.AddFile(_feedDirectory, FirstPluginName, "1.0.0", "plugin.json",
            $$"""{ "hostDependencies": ["{{SharedPackageName}}"] }""");
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (SharedPackageName, "[2.0.0, )"));
        WriteSharedPackages();
        using var loader = new NuGetPluginLoader(CreateOptions(isHostPackage: null));

        // Act
        var result = await loader.LoadPluginsAsync(
            [new NuGetPluginReference(FirstPluginName, "1.0.0"), new NuGetPluginReference(SecondPluginName, "1.0.0")],
            CancellationToken.None);

        // Assert
        AssertBothFailWithTheRangeConflict(result);
    }

    [Fact]
    public async Task WhenOnePluginsOwnDependenciesRequireDisjointRangesOfAHostPackage_ThenItFailsWithTheConflict()
    {
        // Arrange
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, ("SharedCheckLibraryA", "1.0.0"), ("SharedCheckLibraryB", "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, "SharedCheckLibraryA", "1.0.0", null, (SharedPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, "SharedCheckLibraryB", "1.0.0", null, (SharedPackageName, "[2.0.0, )"));
        WriteSharedPackages();
        using var loader = new NuGetPluginLoader(CreateOptions(isHostPackage: name => name == SharedPackageName));

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(FirstPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(FirstPluginName, failure.PackageName);
        Assert.Equal(
            $"Host-shared package version conflicts: {SharedPackageName}: incompatible ranges from " +
            $"'{FirstPluginName}' ([1.0.0, 2.0.0)), '{FirstPluginName}' ([2.0.0, ))",
            failure.Reason);
    }

    public void Dispose()
    {
        Directory.Delete(_feedDirectory, recursive: true);
        Directory.Delete(_cacheDirectory, recursive: true);
    }

    private static void AssertBothFailWithTheRangeConflict(NuGetPluginLoadResult result)
    {
        Assert.Empty(result.LoadedPlugins);
        Assert.Equal([FirstPluginName, SecondPluginName], result.Failures.Select(failure => failure.PackageName).Order());
        Assert.All(result.Failures, failure =>
        {
            Assert.Equal(
                $"Host-shared package version conflicts: {SharedPackageName}: incompatible ranges from " +
                $"'{FirstPluginName}' ([1.0.0, 2.0.0)), '{SecondPluginName}' ([2.0.0, ))",
                failure.Reason);
            var conflict = Assert.IsType<NuGetPluginRangeConflict>(Assert.Single(failure.Conflicts!));
            Assert.Equal(SharedPackageName, conflict.PackageName);
        });
    }

    /// <summary>
    /// Writes the shared package without an assembly, so no test loads it into the default context.
    /// </summary>
    private void WriteSharedPackages()
    {
        TestPackageWriter.Write(_feedDirectory, SharedPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, SharedPackageName, "2.0.0", null);
    }

    private NuGetPluginLoaderOptions CreateOptions(Func<string, bool>? isHostPackage)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
            IsHostPackage = isHostPackage,
        };
    }

    private static string CreateDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "SharedCheck_" + Guid.NewGuid().ToString("N"))).FullName;
    }
}
