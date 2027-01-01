using System.ComponentModel;
using System.Reflection;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Plugins.Models;
using Namotion.Interceptor.Attributes;
using Namotion.NuGet.Plugins;
using Namotion.NuGet.Plugins.Loading;

namespace HomeBlaze.Plugins;

[InterceptorSubject]
public partial class Plugin : ITitleProvider, IIconProvider, IMonitoredService
{
    private readonly NuGetPluginProvider _provider;

    public Plugin(NuGetPluginProvider provider)
    {
        _provider = provider;
        Name = "";
        Version = "";
        Description = "";
        Authors = "";
        IconUrl = null;
        Tags = [];
        HostDependencies = [];
        PrivateDependencies = [];
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        IsRestartRequired = false;
        Assemblies = [];
    }

    [Derived]
    public string Title => string.IsNullOrEmpty(Version) ? Name : $"{Name} v{Version}";

    [Derived]
    public string? IconName => Status == ServiceStatus.Error ? "ErrorOutline" : "Extension";

    [Derived]
    public string? IconColor =>
        IsRestartRequired ? "Warning" :
        Status == ServiceStatus.Running ? "Success" :
        Status == ServiceStatus.Error ? "Error" : "Default";

    [State]
    public partial string Name { get; internal set; }

    [State]
    public partial string Version { get; internal set; }

    [State]
    public partial ServiceStatus Status { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    /// <summary>Whether the plugin was removed or its version changed, which takes effect after a restart.</summary>
    [State]
    public partial bool IsRestartRequired { get; internal set; }

    [State]
    public partial string Description { get; internal set; }

    [State]
    public partial string Authors { get; internal set; }

    [State]
    public partial string? IconUrl { get; internal set; }

    [State]
    public partial string[] Tags { get; internal set; }

    [State]
    [Category("Assemblies")]
    public partial string[] Assemblies { get; internal set; }

    [State]
    [Category("Assemblies")]
    public partial string[] PrivateDependencies { get; internal set; }

    [State]
    [Category("Assemblies")]
    public partial string[] HostDependencies { get; internal set; }

    [Operation(
        Title = "Remove Plugin",
        RequiresConfirmation = true,
        RequiresAdministration = true,
        Purpose = OperationPurpose.Delete,
        Description = "A plugin that is loaded stays in use until HomeBlaze restarts.")]
    public Task RemovePluginAsync() => _provider.RemovePluginAsync(Name);

    /// <summary>
    /// Creates a running plugin that shows a loaded package.
    /// </summary>
    internal static Plugin CreateLoaded(NuGetPluginProvider provider, NuGetPlugin plugin)
    {
        return new Plugin(provider)
        {
            Name = plugin.PackageName,
            Version = plugin.PackageVersion,
            Description = plugin.Metadata.Description,
            Authors = plugin.Metadata.Authors,
            IconUrl = plugin.Metadata.IconUrl,
            Tags = plugin.Metadata.Tags.ToArray(),
            HostDependencies = FormatDependencies(plugin, NuGetDependencyClassification.Host),
            PrivateDependencies = FormatDependencies(plugin, NuGetDependencyClassification.Isolated),
            Assemblies = plugin.Assemblies
                .Select(assembly => FormatAssembly(assembly, suffix: ""))
                .Concat(plugin.SharedAssemblies.Select(assembly => FormatAssembly(assembly, suffix: " (shared)")))
                .ToArray(),
            Status = ServiceStatus.Running
        };
    }

    /// <summary>
    /// Creates a plugin in the Starting status that shows that its package is being loaded.
    /// </summary>
    internal static Plugin CreateStarting(NuGetPluginProvider provider, PluginEntry entry)
    {
        return new Plugin(provider)
        {
            Name = entry.PackageName,
            Version = entry.Version ?? "",
            Status = ServiceStatus.Starting
        };
    }

    /// <summary>
    /// Creates a plugin in the Error status that shows why the package of the entry failed to load.
    /// </summary>
    internal static Plugin CreateFailed(NuGetPluginProvider provider, PluginEntry entry, string reason)
    {
        return new Plugin(provider)
        {
            Name = entry.PackageName,
            Version = entry.Version ?? "",
            Status = ServiceStatus.Error,
            StatusMessage = reason
        };
    }

    private static string[] FormatDependencies(NuGetPlugin plugin, NuGetDependencyClassification classification)
    {
        return plugin.Dependencies
            .Where(dependency => dependency.Classification == classification)
            .Select(dependency => $"{dependency.PackageName} v{dependency.Version}")
            .ToArray();
    }

    private static string FormatAssembly(Assembly assembly, string suffix)
    {
        var name = assembly.GetName();
        return $"{name.Name} v{name.Version?.ToString(3) ?? "?"}{suffix}";
    }
}
