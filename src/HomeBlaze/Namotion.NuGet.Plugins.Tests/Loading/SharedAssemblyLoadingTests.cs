using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Namotion.NuGet.Plugins.Resolution;
using NuGet.Versioning;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

/// <summary>
/// Covers <see cref="NuGetPlugin.SharedAssemblies"/> and the reference verification of plugins with shared packages.
/// Each test uses a shared package name of its own, because its assembly stays loaded in the default context for
/// the rest of the test process.
/// </summary>
public class SharedAssemblyLoadingTests : IClassFixture<ReferenceVerificationFixture>
{
    private const string FirstPluginName = "SharedAssembliesPluginA";

    private const string SecondPluginName = "SharedAssembliesPluginB";

    private const string FailingPluginName = "SharedAssembliesFailingPlugin";

    private readonly ReferenceVerificationFixture _fixture;
    private readonly string _feedDirectory;
    private readonly string _cacheDirectory;

    public SharedAssemblyLoadingTests(ReferenceVerificationFixture fixture)
    {
        _fixture = fixture;
        _feedDirectory = fixture.CreateDirectory();
        _cacheDirectory = fixture.CreateDirectory();
    }

    [Fact]
    public async Task WhenTwoVerifiedPluginsShareAPackage_ThenBothListItsAssemblyFromTheDefaultContextAsShared()
    {
        // Arrange
        const string contractsName = "SharedAssembliesContracts";
        var contractsPath = WriteContractsPackage(contractsName, "1.0.0");
        WritePluginImplementingContract(FirstPluginName, contractsName, contractsPath, "[1.0.0, )");
        WritePluginImplementingContract(SecondPluginName, contractsName, contractsPath, "[1.0.0, )");
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var result = await loader.LoadAsync(FirstPluginName, SecondPluginName);

        // Assert
        result.AssertSuccess();
        Assert.Equal(2, result.LoadedPlugins.Count);
        Assert.All(result.LoadedPlugins, plugin =>
        {
            var sharedAssembly = Assert.Single(plugin.SharedAssemblies);
            Assert.Equal(contractsName, sharedAssembly.GetName().Name);
            Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(sharedAssembly));
            Assert.DoesNotContain(sharedAssembly, plugin.Assemblies);

            // The plugin binds to the shared assembly, not to the copy its verification used.
            var implementation = Assert.Single(plugin.GetTypes(type => type.Name == "Implementation"));
            Assert.Same(sharedAssembly.GetType($"{contractsName}.IContract"), Assert.Single(implementation.GetInterfaces()));
        });
    }

    [Fact]
    public async Task WhenPackagesHoldAssembliesNamedLikeFrameworkAssemblies_ThenOnlyTheExternalSharedAssemblyIsListedAsShared()
    {
        // Arrange
        const string contractsName = "SharedAssembliesOnlyExternalContracts";
        const string reclassifiedPackageName = "SharedAssembliesFrameworkCopy";
        const string hostPackageName = "SharedAssembliesHostLibrary";
        var frameworkPackageName = typeof(JsonSerializer).Assembly.GetName().Name!;
        var contractsPath = WriteContractsPackage(contractsName, "1.0.0");

        // Named after assemblies that the default context resolves from the shared framework.
        TestPackageWriter.AddAssembly(_feedDirectory, contractsName, "1.0.0",
            _fixture.CompileAssembly(typeof(XDocument).Assembly.GetName().Name!, ""));
        TestPackageWriter.Write(_feedDirectory, reclassifiedPackageName, "1.0.0",
            _fixture.CompileAssembly(typeof(Regex).Assembly.GetName().Name!, ""));

        TestPackageWriter.Write(_feedDirectory, FirstPluginName, "1.0.0",
            CompilePluginImplementingContract(FirstPluginName, contractsName, contractsPath),
            (contractsName, "1.0.0"),
            (reclassifiedPackageName, "1.0.0"),
            (hostPackageName, "1.0.0"),
            (frameworkPackageName, $"{typeof(JsonSerializer).Assembly.GetName().Version!.Major}.0.0"));

        // Cached as a loader that has the host package as a private one would with the same cache directory.
        TestPackageWriter.Write(_feedDirectory, hostPackageName, "1.0.0", _fixture.CompileAssembly(hostPackageName, ""));
        using (var cachingLoader = new NuGetPluginLoader(CreateOptions()))
        {
            (await cachingLoader.LoadAsync(hostPackageName)).AssertSuccess();
        }

        var options = CreateOptions(contractsName, hostPackageName, frameworkPackageName);
        options.HostDependencies = HostDependencyResolver.FromAssemblies((hostPackageName, new Version(1, 0, 0)));
        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadAsync(FirstPluginName);

        // Assert
        result.AssertSuccess();
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal([contractsName], plugin.SharedAssemblies.Select(assembly => assembly.GetName().Name));
        Assert.NotNull(Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == contractsName).PackageDirectory);

        var reclassifiedPackage = Assert.Single(plugin.Dependencies, dependency => dependency.PackageName == reclassifiedPackageName);
        Assert.Equal(NuGetDependencyClassification.Host, reclassifiedPackage.Classification);
        Assert.Null(reclassifiedPackage.PackageDirectory);
    }

    [Fact]
    public async Task WhenASharedPackageHoldsAFileThatIsNoAssembly_ThenThePluginFailsTheVerificationAsWithAPrivatePackage()
    {
        // Arrange
        const string contractsName = "SharedAssembliesVerifiedNativeFileContracts";
        var contractsPath = WriteContractsPackage(contractsName, "1.0.0");
        TestPackageWriter.AddFile(_feedDirectory, contractsName, "1.0.0", $"lib/{TestPackageWriter.CurrentFramework}/SharedAssembliesVerifiedNativeFile.dll", "not an assembly");
        WritePluginImplementingContract(FirstPluginName, contractsName, contractsPath, "[1.0.0]");
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var result = await loader.LoadAsync(FirstPluginName);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        Assert.Contains("SharedAssembliesVerifiedNativeFile", Assert.Single(result.Failures).Reason);
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, assembly => assembly.GetName().Name == contractsName);
    }

    [Fact]
    public async Task WhenASharedPackageHoldsAFileThatIsNoAssemblyWithoutVerification_ThenThePluginLoadsWithTheOtherSharedAssemblies()
    {
        // Arrange
        const string contractsName = "SharedAssembliesNativeFileContracts";
        var contractsPath = WriteContractsPackage(contractsName, "1.0.0");
        TestPackageWriter.AddFile(_feedDirectory, contractsName, "1.0.0", $"lib/{TestPackageWriter.CurrentFramework}/SharedAssembliesNativeFile.dll", "not an assembly");
        WritePluginImplementingContract(FirstPluginName, contractsName, contractsPath, "[1.0.0]");
        var options = CreateOptions(contractsName);
        options.VerifyReferences = false;
        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadAsync(FirstPluginName);

        // Assert
        result.AssertSuccess();
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal([contractsName], plugin.SharedAssemblies.Select(assembly => assembly.GetName().Name));
    }

    [Fact]
    public async Task WhenASharedAssemblyFailsToLoadIntoTheDefaultContext_ThenThePluginFails()
    {
        // Arrange
        const string contractsName = "SharedAssembliesMisnamedContracts";
        var contractsPath = WriteContractsPackage(contractsName, "1.0.0");

        // The default context rejects the assembly that the Resolving handler loads for this file name.
        var misnamedPath = _fixture.CompileAssembly("SharedAssembliesOtherName", "");
        var renamedPath = Path.Combine(Path.GetDirectoryName(misnamedPath)!, "SharedAssembliesMisnamed.dll");
        File.Move(misnamedPath, renamedPath);
        TestPackageWriter.AddAssembly(_feedDirectory, contractsName, "1.0.0", renamedPath);

        WritePluginImplementingContract(FirstPluginName, contractsName, contractsPath, "[1.0.0]");
        var options = CreateOptions(contractsName);
        options.VerifyReferences = false;
        using var loader = new NuGetPluginLoader(options);

        // Act
        var result = await loader.LoadAsync(FirstPluginName);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        Assert.Contains("SharedAssembliesMisnamed", Assert.Single(result.Failures).Reason);
    }

    [Fact]
    public async Task WhenAnotherLoaderLoadedAnotherBuildOfTheSharedVersion_ThenAPluginCallingAMemberOnlyInItsOwnBuildFailsTheVerification()
    {
        // Arrange
        const string contractsName = "SharedAssembliesRebuiltContracts";
        var otherFeedDirectory = _fixture.CreateDirectory();
        var firstBuildPath = CompileContracts(contractsName, "");
        var rebuiltPath = CompileContracts(contractsName, "public static void Added() { }");
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", firstBuildPath);
        TestPackageWriter.Write(otherFeedDirectory, contractsName, "1.0.0", rebuiltPath);
        WritePluginImplementingContract(FirstPluginName, contractsName, firstBuildPath, "[1.0.0]");
        WritePluginCallingAdded(contractsName, rebuiltPath, otherFeedDirectory);

        var otherOptions = CreateOptions(contractsName);
        otherOptions.Feeds = [new NuGetFeed("other", otherFeedDirectory)];
        otherOptions.CacheDirectory = _fixture.CreateDirectory();
        using var otherLoader = new NuGetPluginLoader(otherOptions);

        // Disposed, so the registry no longer knows the path of the loaded build.
        using (var firstLoader = new NuGetPluginLoader(CreateOptions(contractsName)))
        {
            (await firstLoader.LoadAsync(FirstPluginName)).AssertSuccess();
        }

        // Act
        var result = await otherLoader.LoadAsync(SecondPluginName);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        Assert.Contains("Added", Assert.Single(result.Failures).Reason);
    }

    [Fact]
    public async Task WhenAnotherLoaderRegisteredAnotherBuildOfTheSharedVersion_ThenAPluginCallingAMemberOnlyInItsOwnBuildFailsTheVerification()
    {
        // Arrange
        const string contractsName = "SharedAssembliesRegisteredContracts";
        var registeredBuildPath = CompileContracts(contractsName, "");
        var rebuiltPath = CompileContracts(contractsName, "public static void Added() { }");
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", rebuiltPath);
        WritePluginCallingAdded(contractsName, rebuiltPath);

        // Stands in for another loader that registered its build from its own cache and has not loaded it yet.
        using var otherRegistry = new SharedHostAssemblyRegistry();
        otherRegistry.AddPackage(new DependencyNode(contractsName, new NuGetVersion(1, 0, 0), []), [registeredBuildPath]);
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var result = await loader.LoadAsync(SecondPluginName);

        // Assert
        Assert.Empty(result.LoadedPlugins);
        Assert.Contains("Added", Assert.Single(result.Failures).Reason);
    }

    [Fact]
    public async Task WhenADependencyInAnotherCasingIsLoadedByALoaderWithAnotherCache_ThenItIsSharedWithItsPackageDirectory()
    {
        // Arrange -- the second plugin resolves version 1.0.0, so only the load itself downloads the loaded version 1.1.0
        const string contractsName = "SharedAssembliesCasingContracts";
        var contractsPath = WriteContractsPackage(contractsName, "1.0.0");
        WritePluginImplementingContract(FirstPluginName, contractsName, WriteContractsPackage(contractsName, "1.1.0"), "[1.1.0]");
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0",
            CompilePluginImplementingContract(SecondPluginName, contractsName, contractsPath),
            (contractsName.ToLowerInvariant(), "1.0.0"));

        var otherOptions = CreateOptions(contractsName);
        otherOptions.CacheDirectory = _fixture.CreateDirectory();
        using var otherLoader = new NuGetPluginLoader(otherOptions);
        (await otherLoader.LoadAsync(FirstPluginName)).AssertSuccess();
        using var loader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var result = await loader.LoadAsync(SecondPluginName);

        // Assert
        result.AssertSuccess();
        var plugin = Assert.Single(result.LoadedPlugins);
        Assert.Equal([contractsName], plugin.SharedAssemblies.Select(assembly => assembly.GetName().Name));
        var dependency = Assert.Single(plugin.Dependencies, dependency => dependency.Classification == NuGetDependencyClassification.Host);
        Assert.Equal("1.1.0", dependency.Version);
        Assert.NotNull(dependency.PackageDirectory);
    }

    [Fact]
    public async Task WhenAPluginWhoseReferencesIntoItsSharedPackageResolveFailsTheVerification_ThenItPinsNoVersionOfThePackage()
    {
        // Arrange
        const string contractsName = "SharedAssembliesUnpinnedContracts";
        var contractsVersion1Path = WriteContractsPackage(contractsName, "1.0.0");
        var contractsVersion2Path = WriteContractsPackage(contractsName, "2.0.0");

        // Version 2 of the host removed a member that the private dependency of the failing plugin calls.
        TestPackageWriter.Write(_feedDirectory, ReferenceVerificationFixture.HostAssemblyName, "2.0.0", _fixture.HostVersion2Path);
        TestPackageWriter.Write(_feedDirectory, ReferenceVerificationFixture.PluginAssemblyName, "1.0.0", _fixture.PluginPath,
            (ReferenceVerificationFixture.HostAssemblyName, "2.0.0"));

        var failingPluginPath = _fixture.CompileAssembly(FailingPluginName, $$"""
            namespace {{FailingPluginName}}
            {
                public class Implementation : {{contractsName}}.IContract
                {
                    public static void Run() => VerifierPlugin.ApiCaller.CallKept();
                }
            }
            """, contractsVersion1Path, _fixture.PluginPath);
        TestPackageWriter.Write(_feedDirectory, FailingPluginName, "1.0.0", failingPluginPath,
            (contractsName, "[1.0.0]"),
            (ReferenceVerificationFixture.PluginAssemblyName, "1.0.0"));
        WritePluginImplementingContract(SecondPluginName, contractsName, contractsVersion2Path, "[2.0.0]");

        using var loader = new NuGetPluginLoader(CreateOptions(contractsName));

        // Act
        var failedResult = await loader.LoadAsync(FailingPluginName);
        var isLoadedAfterFailure = AssemblyLoadContext.Default.Assemblies.Any(assembly => assembly.GetName().Name == contractsName);
        var result = await loader.LoadAsync(SecondPluginName);

        // Assert
        Assert.Empty(failedResult.LoadedPlugins);
        Assert.Contains("Removed", Assert.Single(failedResult.Failures).Reason);
        Assert.False(isLoadedAfterFailure);

        result.AssertSuccess();
        var sharedAssembly = Assert.Single(Assert.Single(result.LoadedPlugins).SharedAssemblies);
        Assert.Equal(new Version(2, 0, 0, 0), sharedAssembly.GetName().Version);
    }

    [Fact]
    public async Task WhenASharedPackageHasATypeWhoseBaseTypeIsMissing_ThenThePluginFailsTheVerificationAndPinsNoVersionOfItsSharedPackages()
    {
        // Arrange
        const string baseName = "SharedAssembliesMissingBase";
        const string contractsName = "SharedAssembliesBrokenContracts";
        var baseVersion1Path = CompileVersioned(baseName, "1.0.0", "");
        var baseVersion2Path = CompileVersioned(baseName, "2.0.0", "public class Base { }");
        TestPackageWriter.Write(_feedDirectory, baseName, "1.0.0", baseVersion1Path);
        TestPackageWriter.Write(_feedDirectory, baseName, "2.0.0", baseVersion2Path);

        // Compiled against a build of the base package that has the base type, which version 1 lacks.
        var contractsPath = _fixture.CompileAssembly(contractsName, $$"""
            namespace {{contractsName}}
            {
                public interface IContract { }

                public class Derived : {{baseName}}.Base { }
            }
            """, CompileVersioned(baseName, "1.0.0", "public class Base { }"));
        TestPackageWriter.Write(_feedDirectory, contractsName, "1.0.0", contractsPath, (baseName, "[1.0.0]"));
        WritePluginImplementingContract(FailingPluginName, contractsName, contractsPath, "[1.0.0]");

        var secondPluginPath = _fixture.CompileAssembly(SecondPluginName, $$"""
            namespace {{SecondPluginName}}
            {
                public class Implementation : {{baseName}}.Base { }
            }
            """, baseVersion2Path);
        TestPackageWriter.Write(_feedDirectory, SecondPluginName, "1.0.0", secondPluginPath, (baseName, "[2.0.0]"));

        using var loader = new NuGetPluginLoader(CreateOptions(baseName, contractsName));

        // Act
        var failedResult = await loader.LoadAsync(FailingPluginName);
        var loadedAssemblyNames = AssemblyLoadContext.Default.Assemblies.Select(assembly => assembly.GetName().Name).ToList();
        var result = await loader.LoadAsync(SecondPluginName);

        // Assert
        Assert.Empty(failedResult.LoadedPlugins);
        Assert.Contains($"'{baseName}.Base'", Assert.Single(failedResult.Failures).Reason);
        Assert.DoesNotContain(contractsName, loadedAssemblyNames);
        Assert.DoesNotContain(baseName, loadedAssemblyNames);

        result.AssertSuccess();
        var sharedAssembly = Assert.Single(Assert.Single(result.LoadedPlugins).SharedAssemblies);
        Assert.Equal(new Version(2, 0, 0, 0), sharedAssembly.GetName().Version);
    }

    private string CompileVersioned(string name, string version, string members)
    {
        return _fixture.CompileAssembly(name, $$"""
            [assembly: System.Reflection.AssemblyVersion("{{version}}.0")]

            namespace {{name}}
            {
                {{members}}
            }
            """);
    }

    private string WriteContractsPackage(string contractsName, string version)
    {
        var path = CompileVersioned(contractsName, version, "public interface IContract { }");
        TestPackageWriter.Write(_feedDirectory, contractsName, version, path);
        return path;
    }

    private string CompileContracts(string contractsName, string apiMembers) =>
        CompileVersioned(contractsName, "1.0.0", "public interface IContract { } public static class Api { " + apiMembers + " }");

    private void WritePluginCallingAdded(string contractsName, string contractsPath, string? feedDirectory = null)
    {
        var pluginPath = _fixture.CompileAssembly(SecondPluginName, $$"""
            namespace {{SecondPluginName}}
            {
                public static class Caller
                {
                    public static void Run() => {{contractsName}}.Api.Added();
                }
            }
            """, contractsPath);
        TestPackageWriter.Write(feedDirectory ?? _feedDirectory, SecondPluginName, "1.0.0", pluginPath, (contractsName, "[1.0.0]"));
    }

    private void WritePluginImplementingContract(string pluginName, string contractsName, string contractsPath, string versionRange)
    {
        TestPackageWriter.Write(_feedDirectory, pluginName, "1.0.0",
            CompilePluginImplementingContract(pluginName, contractsName, contractsPath),
            (contractsName, versionRange));
    }

    private string CompilePluginImplementingContract(string pluginName, string contractsName, string contractsPath)
    {
        return _fixture.CompileAssembly(pluginName, $$"""
            namespace {{pluginName}}
            {
                public class Implementation : {{contractsName}}.IContract { }
            }
            """, contractsPath);
    }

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
