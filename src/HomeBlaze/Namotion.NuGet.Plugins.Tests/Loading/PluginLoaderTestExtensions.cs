using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;
using Xunit;

namespace Namotion.NuGet.Plugins.Tests.Loading;

internal static class PluginLoaderTestExtensions
{
    /// <summary>
    /// Loads version 1.0.0 of each plugin in one call.
    /// </summary>
    public static Task<NuGetPluginLoadResult> LoadAsync(this NuGetPluginLoader loader, params string[] pluginNames)
    {
        return loader.LoadPluginsAsync(pluginNames.Select(name => new NuGetPluginReference(name, "1.0.0")), CancellationToken.None);
    }

    public static void AssertSuccess(this NuGetPluginLoadResult result)
    {
        Assert.True(result.Success, string.Join(", ", result.Failures.Select(failure => failure.Reason)));
    }
}
