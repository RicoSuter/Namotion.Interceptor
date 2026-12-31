using System.Runtime.Loader;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Plugins.Models;
using HomeBlaze.Plugins.StaticAssets;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Xunit;

namespace HomeBlaze.Plugins.Tests.SharedPackages;

/// <summary>
/// Loads plugins that share a package with a subject, a component and static files through
/// <see cref="NuGetPluginProvider"/>, one of them a UI plugin with the subject's page.
/// </summary>
public sealed class SharedPluginPackageTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-shared-plugin-packages-");
    private readonly string _feedDirectory;
    private readonly string _dataDirectory;
    private readonly SharedPluginPackages _packages;
    private readonly TypeProvider _typeProvider = new();
    private readonly PluginStaticAssets _staticAssets = new(NullLogger<PluginStaticAssets>.Instance);

    public SharedPluginPackageTests()
    {
        _feedDirectory = _directory.CreateSubdirectory("Feed").FullName;
        _dataDirectory = _directory.CreateSubdirectory("Data").FullName;
        _packages = new SharedPluginPackages(_feedDirectory, _directory.CreateSubdirectory("Assemblies").FullName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTwoPluginsShareAPackageWithASubject_ThenItsSubjectIsCreatedFromJsonWithItsComponentsAndFiles(bool isUiPluginFirst)
    {
        // Arrange
        using var provider = CreateProvider(sharesPackage: true);
        string[] pluginNames = isUiPluginFirst
            ? [_packages.UiPluginName, _packages.PluginName]
            : [_packages.PluginName, _packages.UiPluginName];
        provider.Plugins = pluginNames.Select(name => new PluginEntry { PackageName = name, Version = SharedPluginPackages.Version }).ToArray();

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        AssertRunningWithSharedAssembly(provider, _packages.PluginName);
        AssertRunningWithSharedAssembly(provider, _packages.UiPluginName);
        AssertSubjectWithItsComponents(CreateSubjectFromJson());
        Assert.True(_staticAssets.TryGetDirectory(_packages.SharedPackageName, out _));
        Assert.Single(_staticAssets.StyleSheets, _packages.StyleSheet);
    }

    [Fact]
    public async Task WhenAUiPluginSharingALoadedPackageIsAddedLater_ThenItsPageIsFoundForTheLoadedSubjectType()
    {
        // Arrange
        using var provider = CreateProvider(sharesPackage: true);
        provider.Plugins = [new PluginEntry { PackageName = _packages.PluginName, Version = SharedPluginPackages.Version }];
        await provider.ReconcileAsync(CancellationToken.None);
        _typeProvider.TryGetType(_packages.SubjectTypeName, out var subjectTypeBefore);

        // Act
        await provider.AddPluginAsync(_packages.UiPluginName, SharedPluginPackages.Version, CancellationToken.None);

        // Assert
        AssertRunningWithSharedAssembly(provider, _packages.UiPluginName);
        Assert.NotNull(subjectTypeBefore);
        Assert.Same(subjectTypeBefore, AssertSubjectWithItsComponents(CreateSubjectFromJson()));
        Assert.False(provider.IsRestartRequired);
    }

    [Fact]
    public async Task WhenTwoProvidersShareAPackage_ThenItsSubjectsAndStaticFilesAreShared()
    {
        // Arrange
        var firstProvider = CreateProvider(sharesPackage: true);
        firstProvider.Plugins = [new PluginEntry { PackageName = _packages.PluginName, Version = SharedPluginPackages.Version }];
        var secondProvider = CreateProvider(sharesPackage: true);
        secondProvider.Plugins = [new PluginEntry { PackageName = _packages.UiPluginName, Version = SharedPluginPackages.Version }];

        // Act
        await firstProvider.ReconcileAsync(CancellationToken.None);
        await secondProvider.ReconcileAsync(CancellationToken.None);
        var createdSubject = CreateSubjectFromJson();

        // Assert
        AssertRunningWithSharedAssembly(firstProvider, _packages.PluginName);
        AssertRunningWithSharedAssembly(secondProvider, _packages.UiPluginName);
        AssertSubjectWithItsComponents(createdSubject);
        Assert.True(_staticAssets.TryGetDirectory(_packages.SharedPackageName, out _));
        Assert.Single(_staticAssets.StyleSheets, styleSheet => styleSheet.StartsWith(_packages.StyleSheet));
    }

    [Fact]
    public async Task WhenAnotherVersionOfTheSharedPackageServesStaticFiles_ThenThePluginStillServesItsOwnFiles()
    {
        // Arrange
        var otherVersionDirectory = _directory.CreateSubdirectory("OtherVersion");
        otherVersionDirectory.CreateSubdirectory("staticwebassets");
        using var otherVersionHandle = _staticAssets.Add(_packages.SharedPackageName, "0.9.0", otherVersionDirectory.FullName);
        using var provider = CreateProvider(sharesPackage: true);
        provider.Plugins = [new PluginEntry { PackageName = _packages.UiPluginName, Version = SharedPluginPackages.Version }];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = provider.LoadedPlugins[_packages.UiPluginName];
        Assert.Equal(ServiceStatus.Running, plugin.Status);
        Assert.Contains($"'{_packages.SharedPackageName}'", plugin.StatusMessage);
        Assert.Contains("0.9.0", plugin.StatusMessage);
        Assert.True(_staticAssets.TryGetDirectory(_packages.UiPluginName, out _));
        Assert.Equal([_packages.UiPluginStyleSheet], _staticAssets.StyleSheets.ToArray());
    }

    [Fact]
    public async Task WhenTwoPluginsHavePrivateCopiesOfAPackage_ThenTheSkippedTypesSuggestDeclaringItShared()
    {
        // Arrange
        using var provider = CreateProvider(sharesPackage: false);
        provider.Plugins =
        [
            new PluginEntry { PackageName = _packages.PluginName, Version = SharedPluginPackages.Version },
            new PluginEntry { PackageName = _packages.UiPluginName, Version = SharedPluginPackages.Version }
        ];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var statusMessages = provider.LoadedPlugins.Values.Select(plugin => plugin.StatusMessage).ToList();
        var statusMessage = Assert.Single(statusMessages, message => message is not null);
        Assert.Contains(_packages.SubjectTypeName, statusMessage);
        Assert.Contains("hostPackages", statusMessage);
    }

    [Fact]
    public async Task WhenAPluginSharingAPackageFailsTheVerification_ThenThePackageIsNotLoadedAndNoneOfTheirTypesAreRegistered()
    {
        // Arrange
        using var provider = CreateProvider(sharesPackage: true);
        provider.Plugins = [new PluginEntry { PackageName = _packages.FailingPluginName, Version = SharedPluginPackages.Version }];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = provider.LoadedPlugins[_packages.FailingPluginName];
        Assert.Equal(ServiceStatus.Error, plugin.Status);
        Assert.StartsWith("References of the plugin do not resolve:", plugin.StatusMessage);
        Assert.False(_typeProvider.TryGetType(_packages.FailingPluginTypeName, out _));
        Assert.False(_typeProvider.TryGetType(_packages.SubjectTypeName, out _));
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, assembly => assembly.GetName().Name == _packages.SharedPackageName);
    }

    private void AssertRunningWithSharedAssembly(NuGetPluginProvider provider, string pluginName)
    {
        var plugin = provider.LoadedPlugins[pluginName];
        Assert.Equal(ServiceStatus.Running, plugin.Status);
        Assert.Null(plugin.StatusMessage);
        Assert.Contains(plugin.Assemblies, assembly => assembly.StartsWith(_packages.SharedPackageName + " v", StringComparison.Ordinal) &&
            assembly.EndsWith(" (shared)", StringComparison.Ordinal));
    }

    private CreatedSubject CreateSubjectFromJson()
    {
        var serializer = new ConfigurableSubjectSerializer(_typeProvider, new ServiceCollection().BuildServiceProvider());
        var subject = serializer.Deserialize($$"""{ "$type": "{{_packages.SubjectTypeName}}", "name": "Shared device" }""");
        Assert.NotNull(subject);
        var components = new SubjectComponentRegistry(_typeProvider);
        return new CreatedSubject(subject,
            components.GetComponent(subject.GetType(), SubjectComponentType.Page),
            components.GetComponent(subject.GetType(), SubjectComponentType.Edit));
    }

    private Type AssertSubjectWithItsComponents(CreatedSubject createdSubject)
    {
        var subjectType = createdSubject.Subject.GetType();
        Assert.Equal(_packages.SubjectTypeName, subjectType.FullName);
        Assert.Equal("Shared device", subjectType.GetProperty("Name")!.GetValue(createdSubject.Subject));
        Assert.Equal($"{_packages.UiPluginName}.SharedDevicePage", createdSubject.Page?.ComponentType.FullName);
        Assert.Equal($"{_packages.SharedPackageName}.SharedDeviceEdit", createdSubject.Edit?.ComponentType.FullName);
        return subjectType;
    }

    private NuGetPluginProvider CreateProvider(bool sharesPackage)
    {
        var provider = new NuGetPluginProvider(_typeProvider, _staticAssets, NullLoggerFactory.Instance)
        {
            Feeds = [new PluginFeedEntry { Name = "local", Url = _feedDirectory }],
            HostPackages = sharesPackage ? [_packages.SharedPackageName] : []
        };

        var context = InterceptorSubjectContext.Create();
        context.AddService<IDataDirectoryProvider>(new TestDataDirectoryProvider(_dataDirectory));
        ((IInterceptorSubject)provider).Context.AddFallbackContext(context);
        return provider;
    }

    public void Dispose()
    {
        try
        {
            _directory.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort: Windows keeps loaded assemblies locked until their context is collected.
        }
    }

    private sealed record CreatedSubject(object Subject, SubjectComponentRegistration? Page, SubjectComponentRegistration? Edit);
}
