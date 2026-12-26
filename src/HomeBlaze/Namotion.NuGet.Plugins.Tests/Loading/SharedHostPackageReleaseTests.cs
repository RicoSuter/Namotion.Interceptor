using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

/// <summary>
/// Releases the shared package versions of plugins that fail, and serializes concurrent load calls. The shared
/// packages have no assembly, so their versions are forgotten when the loaders are disposed.
/// </summary>
public sealed class SharedHostPackageReleaseTests : IDisposable
{
    private const string FirstPackageName = "SharedReleaseP";

    private const string SecondPackageName = "SharedReleaseQ";

    private readonly string _feedDirectory = CreateDirectory();
    private readonly string _cacheDirectory = CreateDirectory();

    [Fact]
    public async Task WhenAPluginFailsReferenceVerification_ThenALaterPluginLoadsAnotherVersionOfItsSharedPackage()
    {
        // Arrange
        WriteSharedPackages(FirstPackageName);
        var corruptAssemblyPath = Path.Combine(Directory.CreateDirectory(Path.Combine(_cacheDirectory, "corrupt")).FullName, "SharedReleaseCorruptPlugin.dll");
        File.WriteAllText(corruptAssemblyPath, "not an assembly");
        TestPackageWriter.Write(_feedDirectory, "SharedReleaseCorruptPlugin", "1.0.0", corruptAssemblyPath, (FirstPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, "SharedReleaseLaterPlugin", "1.0.0", null, (FirstPackageName, "[2.0.0, )"));
        using var loader = new NuGetPluginLoader(CreateOptions(_cacheDirectory, verifyReferences: true));
        var firstResult = await loader.LoadPluginsAsync([new NuGetPluginReference("SharedReleaseCorruptPlugin", "1.0.0")], CancellationToken.None);
        Assert.Equal("SharedReleaseCorruptPlugin", Assert.Single(firstResult.Failures).PackageName);

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference("SharedReleaseLaterPlugin", "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    [Fact]
    public async Task WhenAPluginFailsOnASecondSharedPackage_ThenALaterPluginLoadsAnotherVersionOfTheFirst()
    {
        // Arrange -- no version of the second package lies in [1.5.0, 2.0.0), so both plugins fail after the first was registered
        WriteSharedPackages(FirstPackageName);
        WriteSharedPackages(SecondPackageName);
        TestPackageWriter.Write(_feedDirectory, "SharedReleasePluginX", "1.0.0", null,
            (FirstPackageName, "[1.0.0, 2.0.0)"), (SecondPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, "SharedReleasePluginZ", "1.0.0", null, (SecondPackageName, "[1.5.0, )"));
        TestPackageWriter.Write(_feedDirectory, "SharedReleaseLaterPlugin", "1.0.0", null, (FirstPackageName, "[2.0.0, )"));
        using var loader = new NuGetPluginLoader(CreateOptions(_cacheDirectory, verifyReferences: false));
        var firstResult = await loader.LoadPluginsAsync(
            [new NuGetPluginReference("SharedReleasePluginX", "1.0.0"), new NuGetPluginReference("SharedReleasePluginZ", "1.0.0")],
            CancellationToken.None);
        Assert.Equal(2, firstResult.Failures.Count);

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference("SharedReleaseLaterPlugin", "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    [Fact]
    public async Task WhenAPluginIsUnloaded_ThenTheNextCallOnTheLoaderLoadsAnotherVersionOfItsSharedPackage()
    {
        // Arrange
        WriteSharedPackages(FirstPackageName);
        TestPackageWriter.Write(_feedDirectory, "SharedReleaseUnloadedPlugin", "1.0.0", null, (FirstPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, "SharedReleaseLaterPlugin", "1.0.0", null, (FirstPackageName, "[2.0.0, )"));
        using var loader = new NuGetPluginLoader(CreateOptions(_cacheDirectory, verifyReferences: false));
        var firstResult = await loader.LoadPluginsAsync([new NuGetPluginReference("SharedReleaseUnloadedPlugin", "1.0.0")], CancellationToken.None);
        Assert.True(loader.UnloadPlugin(Assert.Single(firstResult.LoadedPlugins)));

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference("SharedReleaseLaterPlugin", "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    [Fact]
    public async Task WhenTheVersionAnotherLoaderLoadedIsMissingInTheFeeds_ThenThePluginFailsWithTheDownloadFailure()
    {
        // Arrange -- the second loader has its own cache and a feed that only holds 2.0.0 of the shared package
        var secondFeedDirectory = Directory.CreateDirectory(Path.Combine(_cacheDirectory, "secondFeed")).FullName;
        TestPackageWriter.Write(_feedDirectory, FirstPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, "SharedReleaseFirstLoaderPlugin", "1.0.0", null, (FirstPackageName, "[1.0.0, )"));
        TestPackageWriter.Write(secondFeedDirectory, FirstPackageName, "2.0.0", null);
        TestPackageWriter.Write(secondFeedDirectory, "SharedReleaseSecondLoaderPlugin", "1.0.0", null, (FirstPackageName, "[1.0.0, )"));
        using var firstLoader = new NuGetPluginLoader(CreateOptions(Path.Combine(_cacheDirectory, "first"), verifyReferences: false));
        var firstResult = await firstLoader.LoadPluginsAsync([new NuGetPluginReference("SharedReleaseFirstLoaderPlugin", "1.0.0")], CancellationToken.None);
        Assert.True(firstResult.Success, string.Join(", ", firstResult.Failures.Select(failure => failure.Reason)));
        using var secondLoader = new NuGetPluginLoader(
            CreateOptions(Path.Combine(_cacheDirectory, "second"), verifyReferences: false, secondFeedDirectory));

        // Act
        var result = await secondLoader.LoadPluginsAsync([new NuGetPluginReference("SharedReleaseSecondLoaderPlugin", "1.0.0")], CancellationToken.None);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("SharedReleaseSecondLoaderPlugin", failure.PackageName);
        Assert.StartsWith("Download failed: ", failure.Reason);
    }

    [Fact]
    public async Task WhenTwoLoadersLoadPluginsWithCrossedRangesConcurrently_ThenOneLoadsAndTheOtherFails()
    {
        for (var iteration = 0; iteration < 20; iteration++)
        {
            // Arrange -- the plugins declare the packages in opposite order
            var firstPackageName = $"SharedReleaseCrossedP{iteration}";
            var secondPackageName = $"SharedReleaseCrossedQ{iteration}";
            var firstPluginName = $"SharedReleaseCrossedPluginX{iteration}";
            var secondPluginName = $"SharedReleaseCrossedPluginY{iteration}";
            WriteSharedPackages(firstPackageName);
            WriteSharedPackages(secondPackageName);
            TestPackageWriter.Write(_feedDirectory, firstPluginName, "1.0.0", null,
                (firstPackageName, "[1.0.0, 2.0.0)"), (secondPackageName, "[1.0.0, 2.0.0)"));
            TestPackageWriter.Write(_feedDirectory, secondPluginName, "1.0.0", null,
                (secondPackageName, "[2.0.0, )"), (firstPackageName, "[2.0.0, )"));
            using var firstLoader = new NuGetPluginLoader(CreateOptions(Path.Combine(_cacheDirectory, $"first{iteration}"), verifyReferences: false));
            using var secondLoader = new NuGetPluginLoader(CreateOptions(Path.Combine(_cacheDirectory, $"second{iteration}"), verifyReferences: false));

            // Act
            var results = await Task.WhenAll(
                Task.Run(() => firstLoader.LoadPluginsAsync([new NuGetPluginReference(firstPluginName, "1.0.0")], CancellationToken.None)),
                Task.Run(() => secondLoader.LoadPluginsAsync([new NuGetPluginReference(secondPluginName, "1.0.0")], CancellationToken.None)));

            // Assert
            Assert.Single(results, result => result.Success);
            var failure = Assert.Single(results.SelectMany(result => result.Failures));
            Assert.StartsWith("Host-shared package version conflicts: ", failure.Reason);
            Assert.EndsWith("is already loaded", failure.Reason);
        }
    }

    public void Dispose()
    {
        Directory.Delete(_feedDirectory, recursive: true);
        Directory.Delete(_cacheDirectory, recursive: true);
    }

    private void WriteSharedPackages(string packageName)
    {
        TestPackageWriter.Write(_feedDirectory, packageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, packageName, "2.0.0", null);
    }

    private NuGetPluginLoaderOptions CreateOptions(string cacheDirectory, bool verifyReferences, string? feedDirectory = null)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", feedDirectory ?? _feedDirectory)],
            CacheDirectory = cacheDirectory,
            IsHostPackage = name => name.StartsWith("SharedRelease", StringComparison.Ordinal) && !name.Contains("Plugin"),
            VerifyReferences = verifyReferences,
        };
    }

    private static string CreateDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "SharedRelease_" + Guid.NewGuid().ToString("N"))).FullName;
    }
}
