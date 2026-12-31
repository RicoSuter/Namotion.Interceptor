using HomeBlaze.Plugins.Models;
using Namotion.NuGet.Plugins.Configuration;
using Xunit;

namespace HomeBlaze.Plugins.Tests;

public class PluginRestartTrackerTests
{
    [Fact]
    public void WhenLoadedPluginIsRemoved_ThenRestartIsRequired()
    {
        // Arrange
        var tracker = CreateTrackerWithLoadedPlugin("1.0.0", "Skipped 1 types");

        // Act
        var statusMessage = tracker.GetStatusMessage("Loaded.Package", entry: null, out var isRestartRequired);

        // Assert
        Assert.True(isRestartRequired);
        Assert.Equal("Removed. Takes effect after a restart.", statusMessage);
    }

    [Fact]
    public void WhenRemovedPluginIsConfiguredAgain_ThenItsLoadMessageIsShownWithoutRestart()
    {
        // Arrange
        var tracker = CreateTrackerWithLoadedPlugin("1.0.0", "Skipped 1 types");
        tracker.GetStatusMessage("Loaded.Package", entry: null, out _);

        // Act
        var statusMessage = tracker.GetStatusMessage("Loaded.Package", CreateEntry("1.0.0"), out var isRestartRequired);

        // Assert
        Assert.False(isRestartRequired);
        Assert.Equal("Skipped 1 types", statusMessage);
    }

    [Fact]
    public void WhenLoadedPluginVersionChanges_ThenRestartIsRequired()
    {
        // Arrange
        var tracker = CreateTrackerWithLoadedPlugin("1.0.0", statusMessage: null);

        // Act
        var statusMessage = tracker.GetStatusMessage("Loaded.Package", CreateEntry("2.0.0"), out var isRestartRequired);

        // Assert
        Assert.True(isRestartRequired);
        Assert.Equal("Version 2.0.0 takes effect after a restart.", statusMessage);
    }

    [Fact]
    public void WhenVersionChangeIsRevertedInAnotherNotation_ThenRestartIsNotRequired()
    {
        // Arrange
        var tracker = CreateTrackerWithLoadedPlugin("1.0.0", statusMessage: null);
        tracker.GetStatusMessage("Loaded.Package", CreateEntry("2.0.0"), out _);

        // Act
        var statusMessage = tracker.GetStatusMessage("Loaded.Package", CreateEntry("1.0"), out var isRestartRequired);

        // Assert
        Assert.False(isRestartRequired);
        Assert.Null(statusMessage);
    }

    [Fact]
    public void WhenPluginFailedAfterItWasLoaded_ThenItsLoadMessageIsForgotten()
    {
        // Arrange
        var tracker = CreateTrackerWithLoadedPlugin("1.0.0", "Skipped 1 types");

        // Act
        tracker.RecordFailed("Loaded.Package");

        // Assert
        Assert.Null(tracker.GetStatusMessage("Loaded.Package", CreateEntry("1.0.0"), out _));
    }

    [Fact]
    public void WhenNoSettingsAreCaptured_ThenTheyHaveNotChanged()
    {
        // Arrange
        var tracker = new PluginRestartTracker();

        // Act
        var haveChanged = tracker.HaveSettingsChanged(CreateOptions("Feed"), []);

        // Assert
        Assert.False(haveChanged);
    }

    [Theory]
    [InlineData("Feed", null, false)]
    [InlineData("Other", null, true)]
    [InlineData("Feed", "", true)]
    public void WhenSettingsAreCompared_ThenEveryDifferenceCounts(string feedUrl, string? apiKey, bool expectedChanged)
    {
        // Arrange
        var tracker = new PluginRestartTracker();
        tracker.CaptureSettings(CreateOptions("Feed"), ["Shared.*"]);

        // Act
        var haveChanged = tracker.HaveSettingsChanged(CreateOptions(feedUrl, apiKey), ["Shared.*"]);

        // Assert
        Assert.Equal(expectedChanged, haveChanged);
    }

    [Fact]
    public void WhenHostPackagesChange_ThenTheSettingsHaveChanged()
    {
        // Arrange
        var tracker = new PluginRestartTracker();
        tracker.CaptureSettings(CreateOptions("Feed"), ["Shared.*"]);

        // Act
        var haveChanged = tracker.HaveSettingsChanged(CreateOptions("Feed"), ["Shared.*", "Other.*"]);

        // Assert
        Assert.True(haveChanged);
    }

    private static PluginRestartTracker CreateTrackerWithLoadedPlugin(string version, string? statusMessage)
    {
        var tracker = new PluginRestartTracker();
        tracker.RecordLoadAttempt(CreateEntry(version));
        tracker.RecordLoaded("Loaded.Package", statusMessage);
        return tracker;
    }

    private static PluginEntry CreateEntry(string version) => new() { PackageName = "Loaded.Package", Version = version };

    private static NuGetPluginLoaderOptions CreateOptions(string feedUrl, string? apiKey = null) => new()
    {
        Feeds = [new NuGetFeed("local", feedUrl, apiKey)],
        CacheDirectory = "Cache",
        HostIdentifier = "HomeBlaze",
    };
}
