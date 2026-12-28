using System.Runtime.Loader;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

/// <summary>
/// Covers the dependencies of a shared package version that a plugin uses without having resolved it, because another
/// plugin or an earlier call decided the version. A test that loads a package's assembly into the default context uses
/// package names of its own, because the assembly stays loaded for the rest of the test process.
/// </summary>
public class SharedPackageDependencyLoadingTests : IClassFixture<ReferenceVerificationFixture>
{
    private const string NewerPluginName = "SharedDependencyPluginNewer";

    private const string OlderPluginName = "SharedDependencyPluginOlder";

    private const string LaterPluginName = "SharedDependencyPluginLater";

    private readonly ReferenceVerificationFixture _fixture;
    private readonly string _feedDirectory;
    private readonly string _cacheDirectory;

    public SharedPackageDependencyLoadingTests(ReferenceVerificationFixture fixture)
    {
        _fixture = fixture;
        _feedDirectory = fixture.CreateDirectory();
        _cacheDirectory = fixture.CreateDirectory();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAPluginMovedToANewerSharedVersionFailsTheVerification_ThenItPinsNoDependencyOfThatVersion(bool newerFirst)
    {
        // Arrange
        var contractsName = $"SharedDependencyUnpinnedContracts{newerFirst}";
        var dependencyName = $"SharedDependencyUnpinned{newerFirst}";
        var contractsPath = WriteContracts(contractsName, dependencyName, dependencyName);
        WritePlugin(NewerPluginName, $"public static void Run() => {contractsName}.Api.Removed();", contractsPath, (contractsName, "1.1.0"));
        WritePlugin(OlderPluginName, $"public static void Run() => {contractsName}.Api.Removed();", contractsPath, (contractsName, "1.0.0"));
        var dependencyVersion2Path = Compile(dependencyName, "2.0.0", "public class Base { }");
        TestPackageWriter.Write(_feedDirectory, dependencyName, "2.0.0", dependencyVersion2Path);
        WritePlugin(LaterPluginName, $"public {dependencyName}.Base? Value;", dependencyVersion2Path, (dependencyName, "2.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName, dependencyName));

        // Act
        var failedResult = await loader.LoadAsync(InOrder(newerFirst));
        var loadedAssemblyNames = AssemblyLoadContext.Default.Assemblies.Select(assembly => assembly.GetName().Name).ToList();
        var result = await loader.LoadAsync(LaterPluginName);

        // Assert
        Assert.Empty(failedResult.LoadedPlugins);
        Assert.Contains("Removed", Assert.Single(failedResult.Failures, failure => failure.PackageName == OlderPluginName).Reason);
        Assert.DoesNotContain(contractsName, loadedAssemblyNames);
        Assert.DoesNotContain(dependencyName, loadedAssemblyNames);

        result.AssertSuccess();
        AssertShared(Assert.Single(result.LoadedPlugins), (dependencyName, "2.0.0"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAPluginMovedToANewerSharedVersionLoads_ThenItListsTheDependencyOfThatVersion(bool newerFirst)
    {
        // Arrange
        var contractsName = $"SharedDependencyListedContracts{newerFirst}";
        var dependencyName = $"SharedDependencyListed{newerFirst}";
        var contractsPath = WriteContracts(contractsName, dependencyName, dependencyName);
        WritePlugin(NewerPluginName, $"public static void Run() => {contractsName}.Api.Removed();", contractsPath, (contractsName, "1.1.0"));
        WritePlugin(OlderPluginName, $"public {contractsName}.IContract? Value;", contractsPath, (contractsName, "1.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName, dependencyName));

        // Act
        var result = await loader.LoadAsync(InOrder(newerFirst));

        // Assert
        Assert.Equal(NewerPluginName, Assert.Single(result.Failures).PackageName);
        AssertShared(Assert.Single(result.LoadedPlugins), (contractsName, "1.1.0"), (dependencyName, "1.0.0"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenOnlyTheReplacedSharedVersionHasADependency_ThenNoPluginListsOrLoadsIt(bool newerFirst)
    {
        // Arrange
        var contractsName = $"SharedDependencyReplacedContracts{newerFirst}";
        var dependencyName = $"SharedDependencyReplaced{newerFirst}";
        TestPackageWriter.Write(_feedDirectory, dependencyName, "1.0.0", Compile(dependencyName, "1.0.0", ""));
        var contractsVersion1Path = Compile(contractsName, "1.0.0", "public interface IContract { }");
        var contractsVersion2Path = Compile(contractsName, "1.1.0", "public interface IContract { }");
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", contractsVersion1Path, (dependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.1.0", contractsVersion2Path);
        WritePlugin(NewerPluginName, $"public {contractsName}.IContract? Value;", contractsVersion2Path, (contractsName, "1.1.0"));
        WritePlugin(OlderPluginName, $"public {contractsName}.IContract? Value;", contractsVersion1Path, (contractsName, "1.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName, dependencyName));

        // Act
        var result = await loader.LoadAsync(InOrder(newerFirst));

        // Assert
        result.AssertSuccess();
        Assert.Equal(2, result.LoadedPlugins.Count);
        Assert.All(result.LoadedPlugins, plugin => AssertShared(plugin, (contractsName, "1.1.0")));
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, assembly => assembly.GetName().Name == dependencyName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAnotherPluginDecidesTheVersionOfTheDependency_ThenAPluginListsTheDependenciesOfThatVersionToo(bool newerFirst)
    {
        // Arrange -- the packages have no assembly, so no version stays loaded
        const string contractsName = "SharedDependencyChainContracts";
        const string dependencyName = "SharedDependencyChainMiddle";
        const string lastDependencyName = "SharedDependencyChainLast";
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.1.0", null, (dependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, dependencyName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, dependencyName, "2.0.0", null, (lastDependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, lastDependencyName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, NewerPluginName, "1.0.0", null, (contractsName, "1.1.0"));
        TestPackageWriter.Write(_feedDirectory, OlderPluginName, "1.0.0", null, (contractsName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, LaterPluginName, "1.0.0", null, (dependencyName, "2.0.0"));
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName, dependencyName, lastDependencyName));

        // Act
        var result = await loader.LoadAsync([.. InOrder(newerFirst), LaterPluginName]);

        // Assert
        result.AssertSuccess();
        foreach (var pluginName in new[] { NewerPluginName, OlderPluginName })
        {
            var plugin = Assert.Single(result.LoadedPlugins, plugin => plugin.PackageName == pluginName);
            Assert.Equal(
                [(contractsName, "1.1.0"), (lastDependencyName, "1.0.0"), (dependencyName, "2.0.0")],
                GetSharedDependencies(plugin));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenThePluginWithTheNewerSharedVersionFailsBeforeLoading_ThenTheOtherKeepsItsVersionWithoutTheDependency(bool newerFirst)
    {
        // Arrange -- no version of the last package lies in [1.5.0, 2.0.0), so the plugins that require it fail
        const string contractsName = "SharedDependencyRoundContracts";
        const string dependencyName = "SharedDependencyRoundDependency";
        const string unavailableName = "SharedDependencyRoundUnavailable";
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.1.0", null, (dependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, dependencyName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, unavailableName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, unavailableName, "2.0.0", null);
        TestPackageWriter.Write(_feedDirectory, NewerPluginName, "1.0.0", null, (contractsName, "1.1.0"), (unavailableName, "[1.0.0, 2.0.0)"));
        TestPackageWriter.Write(_feedDirectory, OlderPluginName, "1.0.0", null, (contractsName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, LaterPluginName, "1.0.0", null, (unavailableName, "[1.5.0, )"));
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName, dependencyName, unavailableName));

        // Act
        var result = await loader.LoadAsync([.. InOrder(newerFirst), LaterPluginName]);

        // Assert
        Assert.Equal([LaterPluginName, NewerPluginName], result.Failures.Select(failure => failure.PackageName).Order());
        Assert.Equal([(contractsName, "1.0.0")], GetSharedDependencies(Assert.Single(result.LoadedPlugins)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAnotherLoaderLoadedTheNewerSharedVersion_ThenALaterPluginListsItsDependencies(bool isOtherLoaderDisposed)
    {
        // Arrange -- the contracts reach the dependency through a package without assembly, which never loads itself
        var contractsName = $"SharedDependencyEarlierContracts{isOtherLoaderDisposed}";
        var emptyName = $"SharedDependencyEarlierEmpty{isOtherLoaderDisposed}";
        var dependencyName = $"SharedDependencyEarlier{isOtherLoaderDisposed}";
        var contractsPath = WriteContracts(contractsName, dependencyName, emptyName);
        TestPackageWriter.Write(_feedDirectory, emptyName, "1.0.0", null, (dependencyName, "1.0.0"));
        WritePlugin(NewerPluginName, $"public {contractsName}.IContract? Value;", contractsPath, (contractsName, "1.1.0"));
        WritePlugin(OlderPluginName, $"public {contractsName}.IContract? Value;", contractsPath, (contractsName, "1.0.0"));

        using var otherLoader = new NuGetPluginLoader(CreateOptions(contractsName, emptyName, dependencyName));
        (await otherLoader.LoadAsync(NewerPluginName)).AssertSuccess();
        if (isOtherLoaderDisposed)
        {
            otherLoader.Dispose();
        }

        // The later loader does not know that the dependencies are shared.
        var options = CreateOptions(contractsName);
        options.CacheDirectory = _fixture.CreateDirectory();
        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadAsync(OlderPluginName);

        // Assert
        result.AssertSuccess();
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal([(contractsName, "1.1.0"), (emptyName, "1.0.0"), (dependencyName, "1.0.0")], GetSharedDependencies(plugin));
        Assert.Equal([contractsName, dependencyName], plugin.SharedAssemblies.Select(assembly => assembly.GetName().Name).Order());
    }

    [Fact]
    public async Task WhenALoadedSharedVersionDependsOnAPackageThePluginHasAsPrivate_ThenThePluginFailsNamingBoth()
    {
        // Arrange
        const string contractsName = "SharedDependencyPrivateContracts";
        const string dependencyName = "SharedDependencyPrivate";
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.1.0", null, (dependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, dependencyName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, NewerPluginName, "1.0.0", null, (contractsName, "1.1.0"));
        TestPackageWriter.Write(_feedDirectory, OlderPluginName, "1.0.0", null, (contractsName, "1.0.0"), (dependencyName, "1.0.0"));
        using var otherLoader = new NuGetPluginLoader(CreateOptions(contractsName, dependencyName));
        (await otherLoader.LoadAsync(NewerPluginName)).AssertSuccess();
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var result = await loader.LoadAsync(OlderPluginName);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        Assert.Equal(
            $"The host-shared package '{contractsName}' depends on '{dependencyName}', which the host does not provide " +
            $"and which is not host-shared; declare '{dependencyName}' host-shared too.",
            Assert.Single(result.Failures).Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenThePluginWithTheNewerSharedVersionCannotUseItsDependencies_ThenTheOtherKeepsItsVersionWithoutThem(bool newerFirst)
    {
        // Arrange -- the loaded version of the dependency depends on a package that the newer plugin has as private
        const string contractsName = "SharedDependencyRetryContracts";
        const string dependencyName = "SharedDependencyRetry";
        const string lastDependencyName = "SharedDependencyRetryLast";
        TestPackageWriter.Write(_feedDirectory, lastDependencyName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, dependencyName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, dependencyName, "1.5.0", null, (lastDependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", null);
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.1.0", null, (dependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, LaterPluginName, "1.0.0", null, (dependencyName, "1.5.0"));
        TestPackageWriter.Write(_feedDirectory, NewerPluginName, "1.0.0", null, (contractsName, "1.1.0"), (lastDependencyName, "1.0.0"));
        TestPackageWriter.Write(_feedDirectory, OlderPluginName, "1.0.0", null, (contractsName, "1.0.0"));
        using var otherLoader = new NuGetPluginLoader(CreateOptions(dependencyName, lastDependencyName));
        (await otherLoader.LoadAsync(LaterPluginName)).AssertSuccess();
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName, dependencyName));

        // Act
        var result = await loader.LoadAsync(InOrder(newerFirst));

        // Assert
        Assert.Equal(NewerPluginName, Assert.Single(result.Failures).PackageName);
        Assert.Equal([(contractsName, "1.0.0")], GetSharedDependencies(Assert.Single(result.LoadedPlugins)));
    }

    private static string[] InOrder(bool newerFirst) =>
        newerFirst ? [NewerPluginName, OlderPluginName] : [OlderPluginName, NewerPluginName];

    private static IEnumerable<(string PackageName, string Version)> GetSharedDependencies(NuGetPlugin plugin) => plugin.Dependencies
        .Where(dependency => dependency.Classification == NuGetDependencyClassification.Host)
        .Select(dependency => (dependency.PackageName, dependency.Version))
        .Order();

    private static void AssertShared(NuGetPlugin plugin, params (string PackageName, string Version)[] packages)
    {
        Assert.Equal(packages, GetSharedDependencies(plugin));
        Assert.Equal(
            packages.Select(package => (package.PackageName, Version.Parse(package.Version + ".0"))),
            plugin.SharedAssemblies.Select(assembly => (assembly.GetName().Name!, assembly.GetName().Version!)).Order());
    }

    /// <summary>
    /// Writes version 1.0.0 of the dependency and of the contracts, and version 1.1.0 of the contracts, which uses
    /// the dependency through <paramref name="requiredPackageName"/> and no longer has the member <c>Api.Removed</c>.
    /// </summary>
    /// <returns>The path of the assembly of version 1.0.0 of the contracts.</returns>
    private string WriteContracts(string contractsName, string dependencyName, string requiredPackageName)
    {
        var dependencyPath = Compile(dependencyName, "1.0.0", "public class Base { }");
        TestPackageWriter.Write(_feedDirectory, dependencyName, "1.0.0", dependencyPath);

        var version1Path = Compile(contractsName, "1.0.0", "public interface IContract { } public static class Api { public static void Removed() { } }");
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", version1Path);

        var version2Path = Compile(contractsName, "1.1.0", $"public interface IContract {{ }} public static class Api {{ }} public class Derived : {dependencyName}.Base {{ }}", dependencyPath);
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.1.0", version2Path, (requiredPackageName, "1.0.0"));
        return version1Path;
    }

    private void WritePlugin(string pluginName, string member, string referencePath, (string PackageName, string Version) dependency)
    {
        var pluginPath = Compile(pluginName, "1.0.0", $"public class Implementation {{ {member} }}", referencePath);
        TestPackageWriter.Write(_feedDirectory, pluginName, "1.0.0", pluginPath, dependency);
    }

    private string Compile(string name, string version, string types, params string[] referencePaths) =>
        _fixture.CompileAssembly(name, $"[assembly: System.Reflection.AssemblyVersion(\"{version}.0\")] namespace {name} {{ {types} }}", referencePaths);

    private NuGetPluginLoaderOptions CreateOptions(params string[] sharedPackageNames)
    {
        return new NuGetPluginLoaderOptions
        {
            Feeds = [new NuGetFeed("local", _feedDirectory)],
            CacheDirectory = _cacheDirectory,
            IsHostPackage = name => sharedPackageNames.Contains(name),
            VerifyReferences = true,
        };
    }
}
