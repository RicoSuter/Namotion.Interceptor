using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Nodes;
using HomeBlaze.Abstractions;
using HomeBlaze.Plugins.Models;
using HomeBlaze.Plugins.StaticAssets;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.NuGet.Plugins.Configuration;
using Xunit;

namespace HomeBlaze.Plugins.Tests;

public class NuGetPluginProviderTests : IDisposable
{
    private readonly DirectoryInfo _dataDirectory = Directory.CreateTempSubdirectory("homeblaze-plugins-");

    [Fact]
    public async Task WhenPackageIsMissingFromFeed_ThenPluginShowsError()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = provider.LoadedPlugins["Missing.Package"];
        Assert.Equal(ServiceStatus.Error, plugin.Status);
        Assert.False(string.IsNullOrEmpty(plugin.StatusMessage));
        Assert.Equal("Warning", provider.IconColor);
    }

    [Fact]
    public async Task WhenFailedPluginIsRemoved_ThenItDisappearsWithoutRestart()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await provider.ReconcileAsync(CancellationToken.None);

        // Act
        await provider.RemovePluginAsync("Missing.Package");

        // Assert
        Assert.Empty(provider.LoadedPlugins);
        Assert.False(provider.IsRestartRequired);
    }

    [Fact]
    public async Task WhenPluginIsAdded_ThenItIsStillConfiguredAfterTheConfigurationIsReloaded()
    {
        // Arrange
        var (provider, writer, serializer) = CreateProviderInConfigurationWriter();

        // Act
        await provider.AddPluginAsync("Missing.Package", "1.0.0", CancellationToken.None);

        // Assert
        var reloaded = Assert.IsType<NuGetPluginProvider>(serializer.Deserialize(writer.WrittenConfiguration!));
        var entry = Assert.Single(reloaded.Plugins);
        Assert.Equal("Missing.Package", entry.PackageName);
        Assert.Equal("1.0.0", entry.Version);
    }

    [Fact]
    public async Task WhenPluginIsRemoved_ThenItIsNoLongerConfiguredAfterTheConfigurationIsReloaded()
    {
        // Arrange
        var (provider, writer, serializer) = CreateProviderInConfigurationWriter();
        provider.Plugins =
        [
            new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" },
            new PluginEntry { PackageName = "Other.Package", Version = "2.0.0" }
        ];
        await provider.ReconcileAsync(CancellationToken.None);

        // Act
        await provider.RemovePluginAsync("Missing.Package");

        // Assert
        var reloaded = Assert.IsType<NuGetPluginProvider>(serializer.Deserialize(writer.WrittenConfiguration!));
        Assert.Equal(["Other.Package"], reloaded.Plugins.Select(entry => entry.PackageName));
    }

    [Fact]
    public async Task WhenPluginIsAddedWithoutAConfigurationWriter_ThenAWarningSaysItIsNotSaved()
    {
        // Arrange
        var logger = new RecordingLogger();
        var provider = CreateProvider(loggerFactory: new RecordingLoggerFactory(logger));

        // Act
        await provider.AddPluginAsync("Missing.Package", "1.0.0", CancellationToken.None);

        // Assert
        Assert.Contains(logger.Warnings, warning => warning.Contains("not saved"));
    }

    [Fact]
    public async Task WhenAPluginEntryHasNoPackageName_ThenOnlyThatEntryIsSkippedWithAnError()
    {
        // Arrange
        var logger = new RecordingLogger();
        var provider = CreateProvider(loggerFactory: new RecordingLoggerFactory(logger));
        provider.Plugins =
        [
            new PluginEntry { PackageName = null!, Version = "1.0.0" },
            null!,
            new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }
        ];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = Assert.Single(provider.LoadedPlugins).Value;
        Assert.Equal("Missing.Package", plugin.Name);
        Assert.Equal(2, logger.Errors.Count(error => error.Contains("without a package name")));
    }

    [Fact]
    public async Task WhenAPluginIsConfiguredTwice_ThenTheFirstEntryIsUsedAndAWarningNamesTheOther()
    {
        // Arrange
        var logger = new RecordingLogger();
        var provider = CreateProvider(loggerFactory: new RecordingLoggerFactory(logger));
        provider.Plugins =
        [
            new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" },
            new PluginEntry { PackageName = "missing.package", Version = "2.0.0" }
        ];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        Assert.Single(provider.LoadedPlugins);
        var warning = Assert.Single(logger.Warnings, warning => warning.Contains("more than once"));
        Assert.Contains("2.0.0", warning);
    }

    [Fact]
    public void WhenAFeedHasNoName_ThenItIsUsedWithItsUrlAsName()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Feeds = [new PluginFeedEntry { Name = null!, Url = "Feed" }];

        // Act
        var options = provider.CreateLoaderOptions(_dataDirectory.FullName);

        // Assert
        var feed = Assert.Single(options.Feeds);
        Assert.Equal(feed.Url, feed.Name);
    }

    [Fact]
    public async Task WhenFailedPluginVersionChanges_ThenItIsLoadedAgainWithoutRestart()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await provider.ReconcileAsync(CancellationToken.None);
        var failedPlugin = provider.LoadedPlugins["Missing.Package"];

        // Act
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "2.0.0" }];
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = provider.LoadedPlugins["Missing.Package"];
        Assert.NotSame(failedPlugin, plugin);
        Assert.Equal(ServiceStatus.Error, plugin.Status);
        Assert.False(provider.IsRestartRequired);
    }

    [Fact]
    public async Task WhenSettingsChangeAfterEveryPluginFailed_ThenANewLoaderRetriesTheFailedPluginsWithoutRestart()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await provider.ReconcileAsync(CancellationToken.None);
        var failedPlugin = provider.LoadedPlugins["Missing.Package"];
        Assert.Equal(ServiceStatus.Error, failedPlugin.Status);
        var otherCacheDirectory = Path.Combine(_dataDirectory.FullName, "OtherCache");
        var stalePackage = CreateUnpackedPackage(otherCacheDirectory, "Stale.Package");
        PluginCacheMarker.Request(otherCacheDirectory);

        // Act
        Directory.CreateDirectory(Path.Combine(_dataDirectory.FullName, "Other"));
        provider.Feeds = [new PluginFeedEntry { Name = "other", Url = "Other" }];
        provider.CacheDirectory = "OtherCache";
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert: only a new loader runs the requested clear of the cache folder it is created for.
        var plugin = provider.LoadedPlugins["Missing.Package"];
        Assert.NotSame(failedPlugin, plugin);
        Assert.Equal(ServiceStatus.Error, plugin.Status);
        Assert.False(provider.IsRestartRequired);
        Assert.False(Directory.Exists(stalePackage));
    }

    [Fact]
    public async Task WhenNothingChangesAfterEveryPluginFailed_ThenFailedPluginsAreNotRetried()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await provider.ReconcileAsync(CancellationToken.None);
        var failedPlugin = provider.LoadedPlugins["Missing.Package"];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        Assert.Same(failedPlugin, provider.LoadedPlugins["Missing.Package"]);
    }

    [Fact]
    public async Task WhenConfigurationIsApplied_ThenPluginsAreLoadedInBackground()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];

        // Act
        await provider.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            provider.LoadedPlugins.GetValueOrDefault("Missing.Package")?.Status == ServiceStatus.Error);
    }

    [Theory]
    [InlineData("Add")]
    [InlineData("Retry")]
    [InlineData("Remove")]
    public async Task WhenHostStopsBeforeAnOperation_ThenTheOperationIsCanceled(string operation)
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await provider.StartAsync(CancellationToken.None);
        await provider.StopAsync(CancellationToken.None);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation switch
        {
            "Add" => provider.AddPluginAsync("Other.Package", "1.0.0", CancellationToken.None),
            "Retry" => provider.RetryAsync(CancellationToken.None),
            _ => provider.RemovePluginAsync("Missing.Package")
        });
    }

    [Fact]
    public async Task WhenProviderIsRestarted_ThenOperationsAreNotCanceled()
    {
        // Arrange
        var provider = CreateProvider();
        await provider.StartAsync(CancellationToken.None);
        await provider.StopAsync(CancellationToken.None);

        // Act
        await provider.StartAsync(CancellationToken.None);

        // Assert: reaches the normal missing-package failure instead of throwing from a stale cancellation.
        await provider.AddPluginAsync("Missing.Package", "1.0.0", CancellationToken.None);
        Assert.Equal(ServiceStatus.Error, provider.LoadedPlugins["Missing.Package"].Status);
    }

    [Fact]
    public async Task WhenHostStopsWhileApplyingConfigurationInBackground_ThenReconcileIsCanceled()
    {
        // Arrange: hold the load lock so the background reconcile is still waiting on it when StopAsync runs.
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        var loadLock = GetLoadLock(provider);
        await loadLock.WaitAsync();

        // Act
        await provider.ApplyConfigurationAsync(CancellationToken.None);
        await provider.StopAsync(CancellationToken.None);
        loadLock.Release();

        // Assert: a canceled waiter leaves the queue asynchronously, so the release can still hand the lock to the reconcile
        // for a moment. It ends without loading then, while one that was not canceled lists the plugin before it ends.
        await AsyncTestHelpers.WaitUntilAsync(() => loadLock.CurrentCount == 1);
        Assert.Empty(provider.LoadedPlugins);
    }

    [Fact]
    public async Task WhenProviderStarts_ThenStartupStaysOpenUntilItsFirstReconcileFinished()
    {
        // Arrange: hold the load lock so the first reconcile cannot finish yet.
        var gate = new StartupGate();
        var provider = CreateProvider(gate);
        var loadLock = GetLoadLock(provider);
        await loadLock.WaitAsync();

        // Act
        await provider.StartAsync(CancellationToken.None);
        gate.CompleteRootLoad();

        // Assert
        Assert.False(gate.Completed.IsCompleted);
        loadLock.Release();
        await gate.Completed.WaitAsync(TimeSpan.FromSeconds(30));
        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WhenProviderIsRestarted_ThenStartupStaysOpenUntilTheReconcileOfTheNewStartFinished()
    {
        // Arrange: hold the load lock so no reconcile can finish yet.
        var gate = new StartupGate();
        var provider = CreateProvider(gate);
        var loadLock = GetLoadLock(provider);
        await loadLock.WaitAsync();
        await provider.StartAsync(CancellationToken.None);
        await provider.StopAsync(CancellationToken.None);

        // Act
        await provider.StartAsync(CancellationToken.None);
        gate.CompleteRootLoad();

        // Assert
        Assert.False(gate.Completed.IsCompleted);
        loadLock.Release();
        await gate.Completed.WaitAsync(TimeSpan.FromSeconds(30));
        await provider.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WhenProviderStopsBeforeItsFirstReconcileFinished_ThenStartupIsNotHeldOpen()
    {
        // Arrange: hold the load lock so the first reconcile cannot finish.
        var gate = new StartupGate();
        var provider = CreateProvider(gate);
        var loadLock = GetLoadLock(provider);
        await loadLock.WaitAsync();
        await provider.StartAsync(CancellationToken.None);
        gate.CompleteRootLoad();

        // Act
        await provider.StopAsync(CancellationToken.None);

        // Assert
        await gate.Completed.WaitAsync(TimeSpan.FromSeconds(30));
        loadLock.Release();
    }

    [Fact]
    public async Task WhenDifferentPluginsAreAddedConcurrently_ThenBothAreConfigured()
    {
        // Arrange
        var provider = CreateProvider();

        // Act
        await Task.WhenAll(
            Task.Run(() => provider.AddPluginAsync("First.Package", "1.0.0", CancellationToken.None)),
            Task.Run(() => provider.AddPluginAsync("Second.Package", "1.0.0", CancellationToken.None)));

        // Assert
        Assert.Equal(["First.Package", "Second.Package"], provider.Plugins.Select(plugin => plugin.PackageName).Order());
        Assert.Equal(2, provider.LoadedPlugins.Count);
    }

    [Theory]
    [InlineData("""{ "feeds": [] }""", "No feed is configured")]
    [InlineData("""{ "feeds": null }""", "No feed is configured")]
    [InlineData("""{ }""", "No feed is configured")]
    [InlineData("""{ "feeds": { "name": "local", "url": "Feed" } }""", "No feed is configured")]
    [InlineData("""{ "feeds": [{ "name": "internal", "Url": "https://nuget.corp.example/v3/index.json" }] }""", "The feed 'internal' has no URL")]
    [InlineData("""{ "feeds": [{ "name": "local", "url": "Feed" }, { "name": "internal", "url": " " }] }""", "The feed 'internal' has no URL")]
    [InlineData("""{ "feeds": [{ "name": "local", "url": "Feed" }, null] }""", "The feed at position 2 has no URL")]
    public async Task WhenTheFeedsCannotBeUsed_ThenThePluginsFailWithoutAskingAnotherFeed(string json, string reason)
    {
        // Arrange
        var (_, _, serializer) = CreateProviderInConfigurationWriter();
        var configuration = JsonNode.Parse(json)!.AsObject();
        configuration["$type"] = typeof(NuGetPluginProvider).FullName;
        configuration["plugins"] = JsonNode.Parse("""[{ "packageName": "Missing.Package", "version": "1.0.0" }]""");
        var provider = Assert.IsType<NuGetPluginProvider>(serializer.Deserialize(configuration.ToJsonString()));

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = provider.LoadedPlugins["Missing.Package"];
        Assert.Equal(ServiceStatus.Error, plugin.Status);
        Assert.Contains(reason, plugin.StatusMessage);
        Assert.DoesNotContain(provider.CreateLoaderOptions(_dataDirectory.FullName).Feeds, feed => feed.Url.Contains("nuget.org"));
    }

    [Theory]
    [InlineData("""{ "name": "internal", "url": "https://nuget.corp.example/v3/index.json" }""")]
    [InlineData("\"https://nuget.corp.example/v3/index.json\"")]
    [InlineData("""[{ "name": 5, "url": "https://nuget.corp.example/v3/index.json" }]""")]
    public async Task WhenTheFeedsBecomeUnreadableAtRunTime_ThenThePreviousOnesAreNoLongerUsedAndNoSaveReplacesTheValue(string feeds)
    {
        // Arrange
        var (provider, writer, serializer) = CreateProviderInConfigurationWriter();
        await provider.ReconcileAsync(CancellationToken.None);
        var skipped = new List<SkippedConfigurationProperty>();
        serializer.ReplaceConfiguration(
            provider,
            $$"""{ "feeds": {{feeds}}, "plugins": [{ "packageName": "Missing.Package", "version": "1.0.0" }, { "packageName": "Other.Package", "version": "1.0.0" }] }""",
            previouslySkipped: [],
            skipped.Add);
        writer.SkippedProperties = skipped;

        // Act
        await provider.ReconcileAsync(CancellationToken.None);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.AddPluginAsync("New.Package", "1.0.0", CancellationToken.None));
        await provider.RemovePluginAsync("Other.Package");

        // Assert
        Assert.Empty(provider.CreateLoaderOptions(_dataDirectory.FullName).Feeds);
        Assert.StartsWith("No feed is configured, or the value of 'feeds' cannot be read.", provider.LoadedPlugins["Missing.Package"].StatusMessage);
        Assert.StartsWith("No feed is configured", exception.Message);
        var written = JsonNode.Parse(writer.WrittenConfiguration!)!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(feeds), written["feeds"]));
        Assert.Equal("Missing.Package", Assert.Single(written["plugins"]!.AsArray())!["packageName"]!.GetValue<string>());
    }

    [Fact]
    public async Task WhenAReconcileRunsWhileAnEditSetsTheProperties_ThenAnAddedPluginIsNotRequestedFromTheOldFeeds()
    {
        // Arrange: the reconcile runs to its end after the first property of the edit was set.
        var (provider, _, serializer) = CreateProviderInConfigurationWriter();
        await provider.ReconcileAsync(CancellationToken.None);
        string? statusMessage = null;
        var isReconciled = false;
        ((INotifyPropertyChanged)provider).PropertyChanged += (_, args) =>
        {
            if (!isReconciled && args.PropertyName is nameof(NuGetPluginProvider.Plugins) or nameof(NuGetPluginProvider.Feeds))
            {
                isReconciled = true;
                provider.ReconcileAsync(CancellationToken.None).GetAwaiter().GetResult();
                statusMessage = provider.LoadedPlugins.GetValueOrDefault("Missing.Package")?.StatusMessage;
            }
        };

        // Act
        serializer.ReplaceConfiguration(provider, EditWithoutFeeds, previouslySkipped: [], _ => { });

        // Assert
        Assert.True(isReconciled);
        Assert.True(statusMessage is null || statusMessage.StartsWith("No feed is configured", StringComparison.Ordinal), statusMessage);
    }

    [Fact]
    public async Task WhenAnEditIsAppliedWhileAReconcileReadsTheProperties_ThenAnAddedPluginIsNotRequestedFromTheOldFeeds()
    {
        // Arrange: the whole edit is applied between the reads of the plugins and of the feeds.
        var (provider, _, serializer) = CreateProviderInConfigurationWriter();
        ((IInterceptorSubject)provider).Context.AddService<IReadInterceptor>(new RunAfterRead(
            nameof(NuGetPluginProvider.Plugins),
            nameof(NuGetPluginProvider.Feeds),
            () => serializer.ReplaceConfiguration(provider, EditWithoutFeeds, previouslySkipped: [], _ => { })));

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        Assert.Single(provider.Plugins);
        var statusMessage = provider.LoadedPlugins.GetValueOrDefault("Missing.Package")?.StatusMessage;
        Assert.True(statusMessage is null || statusMessage.StartsWith("No feed is configured", StringComparison.Ordinal), statusMessage);
    }

    [Fact]
    public async Task WhenAFeedWithoutAUrlIsRemoved_ThenTheFailedPluginsAreLoadedAgainWithoutRestart()
    {
        // Arrange
        var provider = CreateProvider();
        var usableFeeds = provider.Feeds;
        provider.Feeds = [.. usableFeeds, new PluginFeedEntry { Name = "internal" }];
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await provider.ReconcileAsync(CancellationToken.None);
        Assert.Contains("has no URL", provider.LoadedPlugins["Missing.Package"].StatusMessage);

        // Act
        provider.Feeds = usableFeeds;
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        Assert.DoesNotContain("has no URL", provider.LoadedPlugins["Missing.Package"].StatusMessage);
        Assert.False(provider.IsRestartRequired);
    }

    [Fact]
    public async Task WhenAPluginIsAddedWithoutAUsableFeed_ThenItThrowsAndTheConfigurationIsUnchanged()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Feeds = [];

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.AddPluginAsync("Missing.Package", "1.0.0", CancellationToken.None));

        // Assert
        Assert.Contains("https://api.nuget.org/v3/index.json", exception.Message);
        Assert.Empty(provider.Plugins);
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("2.0.0")]
    public async Task WhenAFailedPluginIsAddedAgain_ThenItsEntryIsReplacedAndLoadedAgain(string version)
    {
        // Arrange
        var provider = CreateProvider();
        await provider.AddPluginAsync("Missing.Package", "1.0.0", CancellationToken.None);
        var failedPlugin = provider.LoadedPlugins["Missing.Package"];
        Assert.Equal("1.0.0", failedPlugin.Version);

        // Act
        await provider.AddPluginAsync("missing.package", version, CancellationToken.None);

        // Assert
        var entry = Assert.Single(provider.Plugins);
        Assert.Equal(version, entry.Version);
        var plugin = Assert.Single(provider.LoadedPlugins).Value;
        Assert.NotSame(failedPlugin, plugin);
        Assert.Equal(version, plugin.Version);
    }

    [Fact]
    public async Task WhenPluginsAreLoading_ThenTheyAreShownAsStarting()
    {
        // Arrange
        var provider = CreateProvider();
        Plugin? loadingPlugin = null;
        string? iconColor = null;
        ((INotifyPropertyChanged)provider).PropertyChanged += (_, args) =>
        {
            if (loadingPlugin is null && args.PropertyName == nameof(NuGetPluginProvider.LoadedPlugins))
            {
                loadingPlugin = provider.LoadedPlugins["Missing.Package"];
                iconColor = provider.IconColor;
            }
        };

        // Act
        await provider.AddPluginAsync("Missing.Package", "1.0.0", CancellationToken.None);

        // Assert
        Assert.NotNull(loadingPlugin);
        Assert.Equal(ServiceStatus.Starting, loadingPlugin.Status);
        Assert.Equal("1.0.0", loadingPlugin.Version);
        Assert.Equal("Default", iconColor);
        Assert.Equal(ServiceStatus.Error, provider.LoadedPlugins["Missing.Package"].Status);
    }

    [Fact]
    public async Task WhenALoadIsCanceled_ThenTheNextReconcileLoadsThePlugin()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var provider = CreateProvider();
        ((INotifyPropertyChanged)provider).PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(NuGetPluginProvider.LoadedPlugins))
            {
                cancellation.Cancel();
            }
        };
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.ReconcileAsync(cancellation.Token));
        Assert.Empty(provider.LoadedPlugins);

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        Assert.Equal(ServiceStatus.Error, provider.LoadedPlugins["Missing.Package"].Status);
    }

    [Fact]
    public void WhenLoaderOptionsAreCreated_ThenReferencesAreVerified()
    {
        // Arrange
        var provider = CreateProvider();

        // Act
        var options = provider.CreateLoaderOptions(_dataDirectory.FullName);

        // Assert
        Assert.True(options.VerifyReferences);
    }

    [Fact]
    public void WhenClearingTheCache_ThenTheMarkerIsWrittenIntoTheDefaultCacheFolder()
    {
        // Arrange
        var provider = CreateProvider();

        // Act
        provider.ClearCache();

        // Assert
        Assert.True(File.Exists(Path.Combine(_dataDirectory.FullName, "Plugins", "Cache", PluginCacheMarker.FileName)));
    }

    [Fact]
    public void WhenClearingAConfiguredCache_ThenTheMarkerIsWrittenIntoItRelativeToTheDataFolder()
    {
        // Arrange
        var provider = CreateProvider();
        provider.CacheDirectory = "OwnCache";

        // Act
        provider.ClearCache();

        // Assert
        Assert.True(File.Exists(Path.Combine(_dataDirectory.FullName, "OwnCache", PluginCacheMarker.FileName)));
    }

    [Fact]
    public void WhenClearingACacheThatIsAFeedFolder_ThenItThrowsAndWritesNoMarker()
    {
        // Arrange
        var provider = CreateProvider();
        provider.CacheDirectory = "Feed";

        // Act & Assert
        Assert.Throws<InvalidOperationException>(provider.ClearCache);
        Assert.False(File.Exists(Path.Combine(_dataDirectory.FullName, "Feed", PluginCacheMarker.FileName)));
    }

    [Fact]
    public async Task WhenAClearWasRequested_ThenTheCacheIsClearedBeforeLoadingAndTheFeedIsKept()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Feeds = [new PluginFeedEntry { Name = "local", Url = "Plugins" }];
        var cacheDirectory = Path.Combine(_dataDirectory.FullName, "Plugins", "Cache");
        var stalePackage = CreateUnpackedPackage(cacheDirectory, "Stale.Package");
        var feedPackage = Path.Combine(_dataDirectory.FullName, "Plugins", "Stale.Package.1.0.0.nupkg");
        File.WriteAllText(feedPackage, "x");
        provider.ClearCache();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        Assert.False(Directory.Exists(stalePackage));
        Assert.False(File.Exists(Path.Combine(cacheDirectory, PluginCacheMarker.FileName)));
        Assert.True(File.Exists(feedPackage));
    }

    [Fact]
    public async Task WhenTheLoaderIsCreatedAgainAtRunTime_ThenARequestedClearWaitsForTheNextStart()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        await provider.ReconcileAsync(CancellationToken.None);
        var cacheDirectory = Path.Combine(_dataDirectory.FullName, "Plugins", "Cache");
        var package = CreateUnpackedPackage(cacheDirectory, "Package.In.Use");
        provider.ClearCache();

        // Act
        provider.HostIdentifier = "OtherHost";
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        Assert.True(Directory.Exists(package));
        Assert.True(File.Exists(Path.Combine(cacheDirectory, PluginCacheMarker.FileName)));
    }

    [Fact]
    public async Task WhenTheCacheFolderIsAFeedFolder_ThenItsPluginsFailToLoadAndTheFeedIsKept()
    {
        // Arrange
        var provider = CreateProvider();
        provider.CacheDirectory = "Feed";
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];
        var feedDirectory = Path.Combine(_dataDirectory.FullName, "Feed");
        var feedPackage = CreateUnpackedPackage(feedDirectory, "Package");
        File.WriteAllText(Path.Combine(feedDirectory, PluginCacheMarker.FileName), string.Empty);

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = provider.LoadedPlugins["Missing.Package"];
        Assert.Equal(ServiceStatus.Error, plugin.Status);
        Assert.Contains("must not be a feed folder", plugin.StatusMessage);
        Assert.True(Directory.Exists(feedPackage));
    }

    [Fact]
    public async Task WhenTheCacheFolderContainsAFileUriFeed_ThenItsPluginsFailToLoad()
    {
        // Arrange
        var provider = CreateProvider();
        provider.Feeds = [new PluginFeedEntry { Name = "local", Url = new Uri(Path.Combine(_dataDirectory.FullName, "Feed")).AbsoluteUri }];
        provider.CacheDirectory = ".";
        provider.Plugins = [new PluginEntry { PackageName = "Missing.Package", Version = "1.0.0" }];

        // Act
        await provider.ReconcileAsync(CancellationToken.None);

        // Assert
        var plugin = provider.LoadedPlugins["Missing.Package"];
        Assert.Equal(ServiceStatus.Error, plugin.Status);
        Assert.Contains("must not be a feed folder", plugin.StatusMessage);
    }

    private const string EditWithoutFeeds = """{ "feeds": [], "plugins": [{ "packageName": "Missing.Package", "version": "1.0.0" }] }""";

    private static string CreateUnpackedPackage(string cacheDirectory, string packageName)
    {
        var packageDirectory = Directory.CreateDirectory(Path.Combine(cacheDirectory, packageName, "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(packageDirectory, packageName + ".nuspec"), "x");
        return packageDirectory;
    }

    private static SemaphoreSlim GetLoadLock(NuGetPluginProvider provider)
    {
        return (SemaphoreSlim)typeof(NuGetPluginProvider)
            .GetField("_loadLock", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(provider)!;
    }

    private NuGetPluginProvider CreateProvider(StartupGate? gate = null, ILoggerFactory? loggerFactory = null)
    {
        Directory.CreateDirectory(Path.Combine(_dataDirectory.FullName, "Feed"));
        var provider = new NuGetPluginProvider(
            new TypeProvider(),
            new PluginStaticAssets(NullLogger<PluginStaticAssets>.Instance),
            loggerFactory ?? NullLoggerFactory.Instance)
        {
            Feeds = [new PluginFeedEntry { Name = "local", Url = "Feed" }]
        };

        var context = InterceptorSubjectContext.Create();
        context.AddService<IDataDirectoryProvider>(new TestDataDirectoryProvider(_dataDirectory.FullName));
        if (gate is not null)
        {
            context.AddService(gate);
        }

        ((IInterceptorSubject)provider).Context.AddFallbackContext(context);
        return provider;
    }

    private (NuGetPluginProvider Provider, TestConfigurationWriter Writer, ConfigurableSubjectSerializer Serializer) CreateProviderInConfigurationWriter()
    {
        var typeProvider = new TypeProvider().AddAssembly(typeof(NuGetPluginProvider).Assembly);
        var services = new ServiceCollection()
            .AddSingleton(typeProvider)
            .AddSingleton(new PluginStaticAssets(NullLogger<PluginStaticAssets>.Instance))
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .BuildServiceProvider();
        var serializer = new ConfigurableSubjectSerializer(typeProvider, services);

        // The serializer reads the configuration properties from the registry, and the provider finds the writer
        // through its parents.
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithParents()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var writer = new TestConfigurationWriter(context) { Serializer = serializer };
        var provider = CreateProvider();
        writer.Provider = provider;
        return (provider, writer, serializer);
    }

    public void Dispose()
    {
        _dataDirectory.Delete(recursive: true);
    }
}
