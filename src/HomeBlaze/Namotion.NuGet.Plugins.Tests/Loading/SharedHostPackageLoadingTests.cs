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
        using var loader = new NuGetPluginLoader(CreateOptions());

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

    [Fact]
    public async Task WhenAPluginFailsOnAnotherSharedPackage_ThenItsRangeDoesNotNarrowTheVersionOtherPluginsLoad()
    {
        // Arrange -- A and C conflict on the second package, so only B remains to choose the first package's version
        const string sharedPackageName = "SharedLoadingNarrowContracts";
        const string otherPackageName = "SharedLoadingNarrowOther";
        const string thirdPluginName = "SharedLoadingPluginC";
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "1.4.0", null);
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "2.1.0", null);
        TestPackageWriter.Write(_feedDirectory, otherPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, otherPackageName, "2.0.0", null);
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null,
            (sharedPackageName, "[1.0.0, 1.5.0)"), (otherPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (sharedPackageName, "[1.0.0, )"));
        TestPackageWriter.Write(_feedDirectory, thirdPluginName, "1.0.0", null, (otherPackageName, "[2.0.0, )"));
        using var loader = new NuGetPluginLoader(CreateOptions(sharedPackageName, otherPackageName));

        // Act
        var result = await loader.LoadPluginsAsync(
            [
                new NuGetPluginReference(FirstPluginName, "1.0.0"),
                new NuGetPluginReference(SecondPluginName, "1.0.0"),
                new NuGetPluginReference(thirdPluginName, "1.0.0"),
            ],
            CancellationToken.None);

        // Assert
        Assert.Equal([FirstPluginName, thirdPluginName], result.Failures.Select(failure => failure.PackageName).Order());
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal(SecondPluginName, plugin.PackageName);
        Assert.Equal("2.1.0", Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == sharedPackageName).Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAPluginFailsOnALaterSharedPackage_ThenItsRangeDoesNotNarrowAnEarlierOneInEitherOrder(bool sharedPackageFirst)
    {
        // Arrange -- no resolved version of the other package lies in [1.5.0, 2.0.0), so A and C fail on it
        const string sharedPackageName = "SharedLoadingOrderContracts";
        const string otherPackageName = "SharedLoadingOrderOther";
        const string thirdPluginName = "SharedLoadingPluginC";
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "1.4.0", null);
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "2.1.0", null);
        TestPackageWriter.Write(_feedDirectory, otherPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, otherPackageName, "2.0.0", null);
        (string, string) sharedDependency = (sharedPackageName, "[1.0.0, 1.5.0)");
        (string, string) otherDependency = (otherPackageName, "[1.0.0, 2.0.0)");
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null,
            sharedPackageFirst ? [sharedDependency, otherDependency] : [otherDependency, sharedDependency]);
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", null, (sharedPackageName, "[1.0.0, )"));
        TestPackageWriter.Write(_feedDirectory, thirdPluginName, "1.0.0", null, (otherPackageName, "[1.5.0, 3.0.0)"));
        using var loader = new NuGetPluginLoader(CreateOptions(sharedPackageName, otherPackageName));

        // Act
        var result = await loader.LoadPluginsAsync(
            [
                new NuGetPluginReference(FirstPluginName, "1.0.0"),
                new NuGetPluginReference(SecondPluginName, "1.0.0"),
                new NuGetPluginReference(thirdPluginName, "1.0.0"),
            ],
            CancellationToken.None);

        // Assert
        Assert.Equal([FirstPluginName, thirdPluginName], result.Failures.Select(failure => failure.PackageName).Order());
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal("2.1.0", Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == sharedPackageName).Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTwoSharedPackagesHaveNoVersionInTheirCommonRange_ThenEveryPluginOfEitherFailsInEitherOrder(bool firstPackageFirst)
    {
        // Arrange -- A resolves 1.0.0 of both packages, C and E resolve 2.0.0, so neither [1.5.0, 2.0.0) holds a resolved version
        const string firstPackageName = "SharedLoadingUnavailableP";
        const string secondPackageName = "SharedLoadingUnavailableQ";
        const string thirdPluginName = "SharedLoadingPluginC";
        const string fourthPluginName = "SharedLoadingPluginE";
        foreach (var packageName in new[] { firstPackageName, secondPackageName })
        {
            TestPackageWriter.Write(_feedDirectory, packageName, "1.0.0", null);
            TestPackageWriter.Write(_feedDirectory, packageName, "2.0.0", null);
        }

        (string, string) firstDependency = (firstPackageName, "[1.0.0, 2.0.0)");
        (string, string) secondDependency = (secondPackageName, "[1.0.0, 2.0.0)");
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null,
            firstPackageFirst ? [firstDependency, secondDependency] : [secondDependency, firstDependency]);
        TestPackageWriter.Write(_feedDirectory, thirdPluginName, "1.0.0", null, (firstPackageName, "[1.5.0, 3.0.0)"));
        TestPackageWriter.Write(_feedDirectory, fourthPluginName, "1.0.0", null, (secondPackageName, "[1.5.0, 3.0.0)"));
        using var loader = new NuGetPluginLoader(CreateOptions(firstPackageName, secondPackageName));

        // Act
        var result = await loader.LoadPluginsAsync(
            [
                new NuGetPluginReference(FirstPluginName, "1.0.0"),
                new NuGetPluginReference(thirdPluginName, "1.0.0"),
                new NuGetPluginReference(fourthPluginName, "1.0.0"),
            ],
            CancellationToken.None);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        Assert.Equal([FirstPluginName, thirdPluginName, fourthPluginName], result.Failures.Select(failure => failure.PackageName).Order());
    }

    [Fact]
    public async Task WhenASharedPackageDependsOnAPackageThatIsNotShared_ThenThePluginFailsNamingBoth()
    {
        // Arrange
        const string sharedPackageName = "SharedLoadingDependingContracts";
        const string helperPackageName = "SharedLoadingHelper";
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "1.0.0", null, (helperPackageName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, helperPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (sharedPackageName, "1.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(sharedPackageName));

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(FirstPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        var failure = Assert.Single(result.Failures);
        Assert.Equal(FirstPluginName, failure.PackageName);
        Assert.Equal(
            $"The host-shared package '{sharedPackageName}' depends on '{helperPackageName}', which the host does not provide " +
            $"and which is not host-shared; declare '{helperPackageName}' host-shared too.",
            failure.Reason);
    }

    [Fact]
    public async Task WhenASharedDependencyOfASharedPackageDependsOnAPackageThatIsNotShared_ThenThePluginFailsNamingThem()
    {
        // Arrange
        const string sharedPackageName = "SharedLoadingChainContracts";
        const string middlePackageName = "SharedLoadingChainMiddle";
        const string helperPackageName = "SharedLoadingChainHelper";
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "1.0.0", null, (middlePackageName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, middlePackageName, "1.0.0", null, (helperPackageName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, helperPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (sharedPackageName, "1.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(sharedPackageName, middlePackageName));

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(FirstPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        var failure = Assert.Single(result.Failures);
        Assert.Equal(
            $"The host-shared package '{middlePackageName}' depends on '{helperPackageName}', which the host does not provide " +
            $"and which is not host-shared; declare '{helperPackageName}' host-shared too.",
            failure.Reason);
    }

    [Fact]
    public async Task WhenOnlyAReplacedVersionOfASharedPackageDependsOnAPackageThatIsNotShared_ThenThePluginLoads()
    {
        // Arrange -- the library upgrade replaces shared 1.0.0, which depends on the helper, with 2.0.0, which does not
        const string sharedPackageName = "SharedLoadingReplacedContracts";
        const string helperPackageName = "SharedLoadingReplacedHelper";
        const string libraryName = "SharedLoadingReplacedLibrary";
        const string upgradingLibraryName = "SharedLoadingReplacedUpgrader";
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "1.0.0", null, (helperPackageName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "2.0.0", null);
        TestPackageWriter.Write(_feedDirectory, helperPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, libraryName, "1.0.0", null, (sharedPackageName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, libraryName, "2.0.0", null, (sharedPackageName, "[2.0.0, )"));
        TestPackageWriter.Write(_feedDirectory, upgradingLibraryName, "1.0.0", null, (libraryName, "[2.0.0, )"));
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null,
            (libraryName, "[1.0.0, 2.0.0)"), (upgradingLibraryName, "1.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(sharedPackageName));

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(FirstPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
        Assert.Equal("2.0.0", Assert.Single(Assert.Single(result.LoadedPlugins).Dependencies, dependency => dependency.PackageName == sharedPackageName).Version);
    }

    [Fact]
    public async Task WhenASharedPackageDependsOnAnotherSharedPackage_ThenThePluginLoads()
    {
        // Arrange
        const string sharedPackageName = "SharedLoadingDependingContracts";
        const string helperPackageName = "SharedLoadingHelper";
        TestPackageWriter.Write(_feedDirectory, sharedPackageName, "1.0.0", null, (helperPackageName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, helperPackageName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (sharedPackageName, "1.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(sharedPackageName, helperPackageName));

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(FirstPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }

    [Fact]
    public async Task WhenAPredicateMatchesAPackageTheHostProvides_ThenItIsNotLookedUpInTheFeeds()
    {
        // Arrange -- the feed does not hold the package
        const string hostPackageName = "SharedLoadingHostProvided";
        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0", null, (hostPackageName, "1.0.0"));
        var options = CreateOptions(hostPackageName);
        options.HostDependencies = HostDependencyResolver.FromAssemblies((hostPackageName, new Version(1, 2, 0)));
        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadPluginsAsync([new NuGetPluginReference(FirstPluginName, "1.0.0")], CancellationToken.None);

        // Assert
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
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

    private NuGetPluginLoaderOptions CreateOptions(params string[] sharedPackageNames)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
            IsHostPackage = sharedPackageNames.Length == 0 ? null : name => sharedPackageNames.Contains(name),
        };
    }
}
