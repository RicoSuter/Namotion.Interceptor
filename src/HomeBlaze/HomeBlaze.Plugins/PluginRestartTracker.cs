using System.Globalization;
using HomeBlaze.Plugins.Models;
using Namotion.NuGet.Plugins.Configuration;
using NuGet.Versioning;

namespace HomeBlaze.Plugins;

/// <summary>
/// Remembers what the loads of a <see cref="NuGetPluginProvider"/> requested, to tell which configuration changes
/// take effect only after a restart. Not thread-safe: the provider uses it under its load lock.
/// </summary>
internal sealed class PluginRestartTracker
{
    // Null and empty are distinct settings for the loader, so null gets its own marker.
    private const string NullMarker = "\u0001";

    // Requested version per package of every load attempt, successful or failed.
    private readonly Dictionary<string, string?> _requestedVersions = new(StringComparer.OrdinalIgnoreCase);

    // Status message of each loaded plugin at load time, shown again once a pending restart change is reverted.
    private readonly Dictionary<string, string?> _loadStatusMessages = new(StringComparer.OrdinalIgnoreCase);

    private string? _loaderSettings;
    private string? _loaderFeeds;

    public void RecordLoadAttempt(PluginEntry entry)
    {
        _requestedVersions[entry.PackageName] = entry.Version;
    }

    public void RecordLoaded(string packageName, string? statusMessage)
    {
        _loadStatusMessages[packageName] = statusMessage;
    }

    public void RecordFailed(string packageName)
    {
        _loadStatusMessages.Remove(packageName);
    }

    /// <summary>
    /// Whether the entry asks for the version its last load attempt requested; false without an attempt.
    /// </summary>
    public bool IsRequestedVersion(PluginEntry entry)
    {
        return _requestedVersions.TryGetValue(entry.PackageName, out var requestedVersion) && IsSameVersion(requestedVersion, entry.Version);
    }

    /// <summary>
    /// Gets the status message of a loaded plugin: why its configured entry takes effect only after a restart, or else
    /// its message at load time.
    /// </summary>
    /// <param name="packageName">The package name of the loaded plugin.</param>
    /// <param name="entry">The configured entry of the plugin, or null when it was removed.</param>
    /// <param name="isRestartRequired">Whether the entry takes effect only after a restart.</param>
    public string? GetStatusMessage(string packageName, PluginEntry? entry, out bool isRestartRequired)
    {
        var restartMessage =
            entry is null ? "Removed. Takes effect after a restart." :
            !IsRequestedVersion(entry) ? $"Version {entry.Version} takes effect after a restart." :
            null;

        isRestartRequired = restartMessage is not null;
        return restartMessage ?? _loadStatusMessages.GetValueOrDefault(packageName);
    }

    /// <summary>
    /// Remembers the settings of the options that the loader is created from.
    /// </summary>
    public void CaptureSettings(NuGetPluginLoaderOptions options, string[] hostPackages)
    {
        _loaderSettings = GetSettings(options, hostPackages);
        _loaderFeeds = GetFeeds(options);
    }

    /// <summary>Whether the feeds differ from the captured ones; false while none are captured.</summary>
    public bool HaveFeedsChanged(NuGetPluginLoaderOptions options)
    {
        return _loaderFeeds is not null && GetFeeds(options) != _loaderFeeds;
    }

    /// <summary>
    /// Whether the settings differ from the captured ones; false while none are captured.
    /// </summary>
    public bool HaveSettingsChanged(NuGetPluginLoaderOptions options, string[] hostPackages)
    {
        return _loaderSettings is not null && GetSettings(options, hostPackages) != _loaderSettings;
    }

    private static bool IsSameVersion(string? version, string? otherVersion)
    {
        return NuGetVersion.TryParse(version, out var parsedVersion) && NuGetVersion.TryParse(otherVersion, out var parsedOtherVersion)
            ? parsedVersion == parsedOtherVersion
            : string.Equals(version, otherVersion, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetFeeds(NuGetPluginLoaderOptions options) =>
        string.Join('\0', options.Feeds.SelectMany(feed => new[] { feed.Name, feed.Url, feed.ApiKey ?? NullMarker }));

    private static string GetSettings(NuGetPluginLoaderOptions options, string[] hostPackages)
    {
        return string.Join('\0', [
            options.Feeds.Count.ToString(CultureInfo.InvariantCulture),
            GetFeeds(options),
            hostPackages.Length.ToString(CultureInfo.InvariantCulture),
            .. hostPackages,
            options.HostIdentifier ?? NullMarker,
            options.CacheDirectory ?? NullMarker
        ]);
    }
}
