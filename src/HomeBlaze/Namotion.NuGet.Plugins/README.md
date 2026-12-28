# Namotion.NuGet.Plugins

A standalone .NET library for loading NuGet packages as plugins at runtime. It provides isolated assembly contexts, transitive dependency resolution, and semantic version compatibility validation, all without runtime reflection or manual assembly management.

## Features

- Download and load NuGet packages as plugins at runtime
- Transitive dependency resolution using the NuGet API
- Per-plugin assembly isolation via `AssemblyLoadContext`
- Automatic host dependency detection from `deps.json`
- Automatic host-shared package discovery via assembly attributes and plugin.json
- Semantic version compatibility validation
- Predicate-based host package matching
- Support for multiple NuGet feeds with authentication
- Local folder feeds (NuGet SDK resolves from directory paths natively)
- Graceful partial failure (one plugin failing does not block others)
- Optional reference verification that rejects a plugin built against a different host API
- Type discovery across loaded plugins

## Installation

```shell
dotnet add package Namotion.NuGet.Plugins
```

## Usage

```csharp
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Loading;

var options = new NuGetPluginLoaderOptions
{
    Feeds = [NuGetFeed.NuGetOrg],
    HostDependencies = HostDependencyResolver.FromDepsJson(),
    HostIdentifier = "MyHost",
    IsHostPackage = name => NuGetPackageNameMatcher.IsMatchAny(name, ["MyCompany.*.Abstractions"]),
};

using var loader = new NuGetPluginLoader(options);

var result = await loader.LoadPluginsAsync(
[
    new NuGetPluginReference("MyCompany.Plugin.Sensors", "1.0.0"),
    new NuGetPluginReference("MyCompany.Plugin.Actuators", "2.1.0"),
], CancellationToken.None);

if (!result.Success)
{
    foreach (var failure in result.Failures)
    {
        Console.WriteLine($"Plugin '{failure.PackageName}' failed: {failure.Reason}");
    }
}

// Access plugin metadata
foreach (var plugin in result.LoadedPlugins)
{
    Console.WriteLine($"Loaded: {plugin.PackageName} v{plugin.PackageVersion}");
    Console.WriteLine($"  Description: {plugin.Metadata.Description}");
    Console.WriteLine($"  Authors: {plugin.Metadata.Authors}");
    Console.WriteLine($"  Dependencies: {plugin.Dependencies.Count}");
}

// Discover types implementing a shared interface
foreach (var type in loader.GetTypes<ISensorDevice>())
{
    Console.WriteLine($"Found sensor: {type.FullName}");
}
```

### Package files

`NuGetPlugin.PackageDirectory` is the folder the plugin package was unpacked to (null when it is not available), and `NuGetPluginDependency.PackageDirectory` that of a private dependency or an external host package (null for a package the host or the shared framework provides). Use it to read files the package ships beside its assemblies; for example, the static web assets of a Razor class library are in its `staticwebassets` subfolder.

Do not change the files of this folder while a loader uses it. Without a `CacheDirectory`, the loader deletes the folder when the loader is disposed.

## Configuration

### NuGetPluginLoaderOptions

| Property | Type | Default | Description |
|---|---|---|---|
| `Feeds` | `IReadOnlyList<NuGetFeed>` | `[NuGetFeed.NuGetOrg]` | NuGet package sources to search, in priority order |
| `IsHostPackage` | `Func<string, bool>?` | `null` | Predicate that determines whether a package should be loaded as a host assembly |
| `HostDependencies` | `HostDependencyResolver?` | `null` | Host dependency map; the packages in it are provided by the host, skipped during resolution and version-checked |
| `HostIdentifier` | `string?` | `null` | Host identifier for matching assembly-level host package attributes. When null, attribute discovery is skipped. |
| `CacheDirectory` | `string?` | `null` | Local directory for downloaded packages (auto-generated temp dir if null) |
| `IncludePrerelease` | `bool` | `false` | Whether a plugin package without a version may load a pre-release as its latest version; dependencies follow their ranges, see [Dependency Resolution](#dependency-resolution) |
| `VerifyReferences` | `bool` | `false` | Whether each plugin's assemblies are checked before loading and a plugin whose references do not resolve is rejected, see [Reference Verification](#reference-verification) |

The `CacheDirectory` option controls where extracted packages are stored. When omitted, a temporary directory with a unique name is created per loader instance: packages are re-downloaded on every application restart. Set `CacheDirectory` to a stable path (e.g., `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp", "plugins")`) to cache packages across restarts. When using multiple `NuGetPluginLoader` instances in the same process, sharing a single `CacheDirectory` is recommended to avoid redundant downloads.

## Host Dependency Resolution

The host dependency map tells the loader which packages and versions the host application already provides. Dependencies already in the host are skipped during resolution: they are neither downloaded nor loaded into plugin-private contexts. The minimum version a plugin requires of each of them is checked against the host's version (see [Version Validation Rules](#version-validation-rules)).

### FromDepsJson (recommended)

Uses `Microsoft.Extensions.DependencyModel` to read the running application's dependency context, which contains all NuGet packages and project references with exact versions. This is the most complete and accurate method.

```csharp
var options = new NuGetPluginLoaderOptions
{
    HostDependencies = HostDependencyResolver.FromDepsJson(),
};
```

The parameterless overload uses `DependencyContext.Default`, which is populated automatically by the runtime from the application's `{app}.deps.json` file. Both NuGet packages and project references are included in the host dependency map.

There are also overloads for specific scenarios:

```csharp
// From a specific assembly's dependency context
HostDependencyResolver.FromDepsJson(typeof(MyApp).Assembly);

// From a deps.json file path (uses DependencyContextJsonReader)
HostDependencyResolver.FromDepsJson("/path/to/app.deps.json");
```

> **Note:** `DependencyContext.Default` is not available for AOT-compiled or single-file published applications. Use one of the `FromAssemblies` overloads in those cases.

### FromAssemblies (loaded assemblies)

Builds the dependency map from actual `Assembly` objects, using their assembly versions. Useful when deps.json is unavailable.

```csharp
var options = new NuGetPluginLoaderOptions
{
    HostDependencies = HostDependencyResolver.FromAssemblies(
        AppDomain.CurrentDomain.GetAssemblies()),
};
```

### FromAssemblies (explicit tuples)

For testing or edge cases, you can provide name/version pairs manually:

```csharp
var options = new NuGetPluginLoaderOptions
{
    HostDependencies = HostDependencyResolver.FromAssemblies(
        ("Microsoft.Extensions.Logging", new Version(9, 0, 0)),
        ("System.Text.Json", new Version(9, 0, 0))),
};
```

### Shared framework packages

The `deps.json` file does not list the packages that the running shared frameworks provide, for example `Microsoft.Extensions.Hosting.Abstractions` or `Microsoft.AspNetCore.Components.Web` in an ASP.NET Core host. The loader treats a package as provided by the host when the running shared framework provides an assembly whose name equals the package id: an entry of the runtime's Trusted Platform Assemblies (TPA) list outside the application's directory. It neither looks such a package up nor downloads it, so the feeds need not hold it and no configuration is needed. The host application's own assemblies, which the TPA list also holds, do not count; set `HostDependencies`, for example from `deps.json`, to skip them.

A plugin built against an older version of such a package loads and binds to the host's assembly. When it requires a newer major or minor version than the assembly the host provides, the plugin fails with a reason that names the package, the required version and the host's assembly version.

A self-contained application carries no shared framework, and single-file and native AOT applications provide no TPA list. There, these packages are looked up in the feeds like any other unless `HostDependencies` covers them.

## Host Package Sharing

Plugins typically need to share certain packages with the host application so that types like interfaces and contracts have the same identity across all contexts. There are three mechanisms for declaring which packages should be host-shared, each suited to a different actor:

| Actor | Mechanism | When to use |
|---|---|---|
| Contract/abstractions author | Assembly attribute | You own the shared library and want it always treated as host (requires matching `HostIdentifier` on the host) |
| Plugin author | `plugin.json` manifest | You depend on a third-party contract you don't own |
| Host author | `IsHostPackage` predicate in loader options | Manual fallback / escape hatch |

All three mechanisms are additive: a package is host-shared if *any* source declares it so.

A host-shared package is not limited to contracts: it may contain implementations, UI components and static files that several plugins use, and all of them then use the same types. A host registers the types of `NuGetPlugin.SharedAssemblies` next to those of `NuGetPlugin.Assemblies`, and finds the unpacked package in `NuGetPluginDependency.PackageDirectory`. A new version of a shared package needs a restart, see [Reload behavior](#reload-behavior).

### IsHostPackage predicate

The `IsHostPackage` predicate on `NuGetPluginLoaderOptions` determines which plugin dependencies should be treated as host assemblies rather than loaded into isolated plugin contexts.

Packages for which the predicate returns `true` are resolved and downloaded from the configured feeds like any other dependency and loaded into the default `AssemblyLoadContext`, making them available to both the host and all plugins. A package that `HostDependencies` or the shared framework already provides keeps their rules and is not downloaded; any other matched package must be in a feed. See [External host packages](#external-host-packages) for the version that loads.

```csharp
var options = new NuGetPluginLoaderOptions
{
    // Use NuGetPackageNameMatcher for glob-based matching
    IsHostPackage = name => NuGetPackageNameMatcher.IsMatchAny(name,
    [
        "MyCompany.*.Abstractions",  // Shared interface packages
        "Shared.Contracts",          // Exact match
    ]),
};
```

The `NuGetPackageNameMatcher` utility class provides glob-based matching where `*` matches one or more characters including dots, consistent with NuGet package source mapping conventions:

| Pattern | Matches | Does not match |
|---|---|---|
| `MyCompany.*.Abstractions` | `MyCompany.Devices.Abstractions`, `MyCompany.Devices.Philips.Abstractions` | `Microsoft.Extensions.Logging.Abstractions` |
| `MyCompany.*` | `MyCompany.Core`, `MyCompany.Devices`, `MyCompany.Devices.Philips.Hue` | `OtherCompany.Core` |
| `Exact.Package` | `Exact.Package` | `Exact.Package.Extra` |

You can also use any custom logic:

```csharp
var options = new NuGetPluginLoaderOptions
{
    IsHostPackage = name => name.StartsWith("MyCompany.") && name.EndsWith(".Abstractions"),
};
```

### Assembly attribute

The author of a shared contract package adds a single assembly-level attribute with a host identifier value:

```csharp
[assembly: AssemblyMetadata("Namotion.NuGet.Plugins.HostPackage", "MyHost")]
```

The value is a host identifier (not a boolean). For this attribute to take effect, the host application must configure `HostIdentifier = "MyHost"` in `NuGetPluginLoaderOptions`. Matching is case-insensitive. When `HostIdentifier` is null (the default), assembly attribute discovery is skipped entirely.

This uses `System.Reflection.AssemblyMetadataAttribute` from the BCL, so it requires zero additional dependencies. The loader reads this attribute via `System.Reflection.Metadata` from the extracted DLL on disk, without loading the assembly into any `AssemblyLoadContext`.

### plugin.json hostDependencies

The plugin author creates a `plugin.json` file in their project listing packages that should be host-shared:

```json
{
  "schemaVersion": 1,
  "hostDependencies": ["ThirdParty.Contracts"]
}
```

And includes it in the nupkg via the csproj:

```xml
<None Include="plugin.json" Pack="true" PackagePath="" />
```

The loader reads `plugin.json` from the root of the extracted nupkg. This is useful when the plugin depends on a third-party contract package that does not have the `HostPackage` assembly attribute.

## Plugin Manifest (plugin.json)

The `plugin.json` file is an optional manifest that a plugin author can include in the root of their NuGet package. It allows the plugin to declare host dependencies and carry consumer-defined metadata.

### Schema

The loader owns two fields:

| Field | Type | Purpose |
|---|---|---|
| `schemaVersion` | `int` | Format version for forward compatibility (currently `1`) |
| `hostDependencies` | `string[]` | Package names to classify as host-shared |

Everything else in the JSON file is consumer-defined and opaque to the loader. The full parsed JSON is exposed via `NuGetPlugin.PluginManifest` as `JsonElement?`, so consumers can read their own custom fields without any coupling to the loader.

### Example

```json
{
  "schemaVersion": 1,
  "hostDependencies": ["MyCompany.Abstractions"],
  "minimumHostVersion": "3.0.0",
  "diRegistrations": ["MyCompany.Device1.SensorService"]
}
```

In this example, the loader reads `schemaVersion` and `hostDependencies`. The host application reads `minimumHostVersion` and `diRegistrations` from `plugin.PluginManifest`, so the loader is not coupled to any specific host.

### Accessing the manifest

```csharp
foreach (var plugin in result.LoadedPlugins)
{
    if (plugin.PluginManifest is { } manifest)
    {
        if (manifest.TryGetProperty("minimumHostVersion", out var version))
        {
            Console.WriteLine($"Plugin requires host >= {version.GetString()}");
        }
    }
}
```

If the package does not contain a `plugin.json`, `PluginManifest` is `null`. If the file exists but does not hold a valid JSON object, it is silently ignored and `PluginManifest` is `null`.

## Feeds and Authentication

Configure multiple NuGet feeds with optional API key authentication. The NuGet client retries requests to HTTP feeds, downloads included, on transient errors. The loader's logger receives the client's retries and errors as warnings and its other messages, such as each HTTP request, as debug messages.

### Feed resolution order

Feeds are tried in the order they are listed. When choosing the version of a package (see [Dependency Resolution](#dependency-resolution)):
- If a feed **has a matching version**: the version is chosen from this feed alone; subsequent feeds are not tried, even if they have a lower matching version.
- If a feed **has no matching version** (the package is not found, or none of its versions satisfies the range): the next feed is tried.
- If a feed **fails** (network error, authentication error, unreadable package): the plugin fails immediately with the feed's name, the package and the cause, such as the HTTP status code. Subsequent feeds are **not** tried as a fallback.

A package is downloaded from the first feed that has the chosen version, which is the feed that decided.

This means feed order implies trust priority. An internal feed listed before nuget.org resolves internal packages from the trusted source as long as it has a matching version. A range that only a later feed satisfies resolves there, so reserve the prefix of internal packages on public feeds or keep the internal feed complete. If the internal feed is unreachable, loading fails rather than silently falling back to a public feed, which prevents dependency confusion attacks. NuGet's restore instead picks the best matching version across all sources, where a public package of the same name with a lower matching version would win.

Feeds can be remote NuGet V3 service index URLs or local folder paths. The NuGet SDK resolves packages from local directories natively, so a folder containing `.nupkg` files works as a feed without any special handling.

```csharp
var options = new NuGetPluginLoaderOptions
{
    Feeds =
    [
        // Local folder feed (packages resolved from directory)
        new NuGetFeed("local", "/path/to/plugins"),

        // Public feed (default)
        NuGetFeed.NuGetOrg,

        // Private Azure DevOps feed
        new NuGetFeed(
            "private",
            "https://pkgs.dev.azure.com/myorg/_packaging/myfeed/nuget/v3/index.json",
            apiKey: "your-pat-token"),

        // Private GitHub Packages feed
        new NuGetFeed(
            "github",
            "https://nuget.pkg.github.com/myorg/index.json",
            apiKey: "ghp_token"),
    ],
};
```

## Type Discovery

After loading plugins, you can discover types across all loaded plugins:

```csharp
// Find all types implementing an interface
IEnumerable<Type> sensorTypes = loader.GetTypes<ISensorDevice>();

// Find types with a custom predicate
IEnumerable<Type> allControllers = loader.GetTypes(
    type => type.Name.EndsWith("Controller") && !type.IsAbstract);

// Per-plugin discovery
foreach (var plugin in loader.LoadedPlugins)
{
    var types = plugin.GetTypes<ISensorDevice>();
    Console.WriteLine($"{plugin.PackageName}: {types.Count()} sensor types");
}
```

`GetTypes<T>()` returns concrete (non-abstract, non-interface) types assignable to `T`. The type `T` must come from a host assembly so that the type identity matches across the host and plugin contexts. It searches `NuGetPlugin.Assemblies` only, not `NuGetPlugin.SharedAssemblies`.

## Unloading Plugins

Individual plugins can be unloaded at runtime:

```csharp
var plugin = loader.LoadedPlugins.First(p => p.PackageName == "MyCompany.Plugin.Sensors");
bool wasUnloaded = loader.UnloadPlugin(plugin);
```

This disposes the plugin's `AssemblyLoadContext` (which is collectible), allowing the runtime to reclaim the loaded assemblies. Note that any objects instantiated from plugin types must be released before the GC can fully collect the context.

Disposing the `NuGetPluginLoader` itself unloads all plugins and removes the default context resolving hook.

### Reload behavior

**What can be reloaded without restart:**
- Plugin-private (Isolated) assemblies live in collectible `AssemblyLoadContext` instances and are fully unloadable. Reloading plugins with different private dependencies works without process restart.

**What requires a process restart:**
- External host assemblies (loaded into the default `AssemblyLoadContext` via `IsHostPackage`, assembly attributes, or plugin.json) cannot be unloaded. They accumulate across reload cycles. A plugin loaded later that requires a version range of an external host package excluding the loaded version fails, see [Version Validation Rules](#version-validation-rules); a process restart is needed to load it.

**Host assemblies from deps.json** are already loaded before the plugin system starts and are not affected by plugin lifecycle.

## Failure Handling

The loader distinguishes between two levels of failure:

### Plugin-level failures (isolated)

All failures are isolated to the affected plugin while other plugins continue loading normally:

- **Version conflicts with host dependencies**: see [Version Validation Rules](#version-validation-rules); reported in `NuGetPluginLoadResult.Failures` with a `NuGetPluginHostConflict` per package in `Conflicts`
- **Incompatible version ranges for shared host packages**: see [Version Validation Rules](#version-validation-rules); reported in `NuGetPluginLoadResult.Failures` with a `NuGetPluginRangeConflict` in `Conflicts` when the plugins' ranges have no common subset, or a `NuGetPluginHostConflict` per range that excludes the version already loaded
- **No available version of a shared host package in the range all plugins accept, or its download fails**: reported in `NuGetPluginLoadResult.Failures` for every plugin that requires it
- **A shared host package depends on a package that the host does not provide and that is not host-shared**: reported in `NuGetPluginLoadResult.Failures` with a reason that names both packages, see [External host packages](#external-host-packages)
- **Package not found or download error**: reported in `NuGetPluginLoadResult.Failures`
- **Dependency resolution failure**: reported in `NuGetPluginLoadResult.Failures`, with NuGet's dependency paths for the failures restore reports, see [Dependency Resolution](#dependency-resolution)
- **Load context or plugin creation error**: reported in `NuGetPluginLoadResult.Failures`
- **Assembly load error or unresolved references, when `VerifyReferences` is on**: reported in `NuGetPluginLoadResult.Failures`, see [Reference Verification](#reference-verification). With the option off, an assembly of the plugin or its private dependencies that fails to load is logged and skipped; for external host packages, see [External host packages](#external-host-packages).

```csharp
var result = await loader.LoadPluginsAsync(plugins, cancellationToken);

// All failures are reported in the result:
foreach (var failure in result.Failures)
{
    logger.LogWarning("Plugin '{Plugin}' failed to load: {Reason}",
        failure.PackageName, failure.Reason);

    if (failure.Conflicts != null)
    {
        foreach (var conflict in failure.Conflicts)
        {
            switch (conflict)
            {
                case NuGetPluginHostConflict host:
                    logger.LogWarning("  Host conflict: {Package} requires {Required} but host has {HostVersion} (plugin {Plugin})",
                        host.PackageName, host.RequiredVersion, host.HostVersion, host.PluginName);
                    break;
                case NuGetPluginRangeConflict range:
                    logger.LogWarning("  Range conflict: {Package} has incompatible ranges from {Plugins}",
                        range.PackageName, string.Join(", ", range.PluginRanges.Select(r => $"'{r.PluginName}' ({r.VersionRange})")));
                    break;
            }
        }
    }
}

// Successfully loaded plugins are available regardless of other failures:
foreach (var plugin in result.LoadedPlugins)
{
    logger.LogInformation("Loaded plugin '{Plugin}' v{Version} with {Count} assemblies.",
        plugin.PackageName, plugin.PackageVersion, plugin.Assemblies.Count);
}
```

## Reference Verification

A plugin built against a different version of a host assembly can load without an error and fail only when it first calls a member the host no longer has, often with a `MissingMethodException` long after startup. This is likely when the host's assemblies keep the same assembly version across releases, because the runtime then binds any build of the plugin to them. Set `VerifyReferences = true` to find such a plugin while loading it:

```csharp
var options = new NuGetPluginLoaderOptions
{
    VerifyReferences = true,
};
```

Before loading a plugin, the loader checks the assemblies of the plugin package and its private dependencies, where code often lives, and those of its external host packages that the default context has not loaded yet. All types of each assembly must load, and every type and member reference in its metadata must resolve, against host, shared and private assemblies alike. An assembly that fails to load also fails the check.

The check runs in a separate collectible context that is unloaded afterwards. An assembly of the plugin's external host packages that the default context has already loaded resolves to that assembly. Any other is checked as a copy of the file the default context would load for it, which may be in another loader's cache. So a plugin that fails the check loads none of its external host packages into the default context, which would keep their version until the process exits. A name the check cannot resolve in its context, such as an assembly outside the plugin's dependencies, falls back to the default context, which may load it. A load call whose plugins have no external host packages does not wait for calls that do, so such a fallback can load a shared assembly that another call is still checking, which then keeps its version even if that call's plugin fails.

A plugin that fails the check is not loaded and is reported in `NuGetPluginLoadResult.Failures` like any other plugin failure, with a reason that starts with `References of the plugin do not resolve:` and lists the first 20 problems. Other plugins keep loading.

The check finds what is missing, not what changed:

- **Behavior changes**: a member whose signature stays the same but whose behavior changed is not detected.
- **Reflection**: types and members a plugin reaches only by name at runtime, such as through `Type.GetType` or `GetMethod`, are not in its metadata and are not checked.
- **References that need a generic context**: a reference whose resolution depends on the type arguments of a generic type or method is skipped.

The check can also reject a plugin that would have worked. A private dependency that references an assembly it never needs at run time, such as an optional or platform-specific one, fails the plugin with a `FileNotFoundException` message for that assembly.

The check reads the metadata of every assembly of a plugin and loads all its types, and the plugin's assemblies are loaded twice, so it adds load time that grows with the plugin's size.

## Limitations

- **No native library support**: the unpacker reads only `lib/<tfm>/`, so the `runtimes/<rid>/` folder inside NuGet packages is ignored and its assets are not loaded; plugins with native dependencies (e.g., `libgit2sharp`) will not work.
- **No hot-reload**: changing a plugin requires unloading and reloading; there is no in-place update mechanism.
- **No deps.json for AOT or single-file**: AOT-compiled and single-file published applications do not generate `deps.json`. Use `HostDependencyResolver.FromAssemblies()` instead.
- **No plugin-to-plugin direct dependencies**: plugins cannot reference types from other plugins. Use `IsHostPackage` to share contracts via host-loaded packages, or use assembly attributes / plugin.json for automatic discovery.
- **No plugin signing or trust verification**: packages are loaded without signature validation.
- **Host assemblies are permanent**: external host packages loaded into the default `AssemblyLoadContext` cannot be unloaded by the .NET runtime. They accumulate across plugin reload cycles; a process restart clears them.
- **`FromAssemblies()` version accuracy**: the `HostDependencyResolver.FromAssemblies()` fallback uses assembly versions (e.g., `9.0.0.0`) which may diverge from NuGet package versions (e.g., `9.0.5`). An assembly version that lags the package's minor version makes the version check reject a compatible plugin. Prefer `FromDepsJson()` when available.
- **Framework reference assemblies**: framework assemblies (e.g., `System.Text.Json` from the shared runtime) are not listed in `deps.json` as NuGet packages. The loader detects the packages of the running shared framework, see [Shared framework packages](#shared-framework-packages), which also covers self-contained, single-file and AOT-published applications.
- **Assembly version vs. NuGet version**: third-party packages may have assembly versions that diverge from their NuGet package versions (e.g., assembly version `4.0.0.0` for NuGet version `13.0.3`). The version validation uses NuGet versions from `deps.json`, but runtime assembly binding uses assembly versions. This can cause `FileLoadException` at runtime for third-party host packages that bump their assembly version on every release, even when the NuGet version validation passes. Microsoft packages handle this correctly via unification.

## Thread Safety

- `LoadPluginsAsync` is not thread-safe and must not be called concurrently on the same loader instance.
- The loaded versions of external host packages are shared by all loaders in the process. From the version check of external host packages to the loading of the plugin assemblies, `LoadPluginsAsync` calls whose plugins require external host packages run one at a time across all loaders, so concurrent calls on different loaders end as if they had run one after another. Resolution and downloads run concurrently: the versions the plugins resolved are downloaded beforehand, and only a version that another loader loaded from another cache directory is downloaded while other calls wait. Calls without external host packages do not wait. A loader that releases a version concurrently, because it is disposed or a call without external host packages drops the versions its plugins no longer use, can make another call fail a plugin against a version that was released during that call.
- A loader disposed while its `LoadPluginsAsync` call runs makes that call throw an `ObjectDisposedException` unless the call completed first.
- Package extraction is safe when loaders or processes share a cache directory. A concurrent or interrupted extraction never leaves a partially extracted package in the cache.
- `GetTypes<T>()` and `LoadedPlugins` are safe to call from any thread after loading completes.

## Architecture and Internals

This section describes the internal design of the loader. It is not required for using the library, but is useful for understanding its behavior in detail or contributing to it.

### Load Pipeline

The loader processes plugins through seven sequential phases:

```mermaid
flowchart TD
    A["Phase 1: Resolve"] --> B["Phase 2: Classify"]
    B --> C["Phase 3: Validate"]
    C --> D["Phase 4: Download"]
    D --> D2["Phase 5: Discover Host-Shared"]
    D2 --> E["Phase 6: Load Host Packages"]
    E --> F["Phase 7: Load Plugins"]

    A -.- A1["Resolve each dependency graph\nwith NuGet's restore algorithm\n(known host dependencies and\nshared framework packages are leaves)"]
    B -.- B1["Categorize each dependency\nas host, entry, or isolated"]
    C -.- C1["Check the required versions\nof deps.json host packages\nagainst the host"]
    D -.- D1["Download packages not\nalready in local cache"]
    D2 -.- D2a["Scan assembly attributes,\nplugin.json, and IsHostPackage\npredicate for host-shared packages,\nthen check their required ranges\nagainst loaded versions and\nacross plugins"]
    E -.- E1["Register external host packages\nfor the default AssemblyLoadContext\nin a version all plugins accept"]
    F -.- F1["Optionally verify references in\na throwaway context, load assemblies\ninto an isolated AssemblyLoadContext\nper plugin, then load its external\nhost packages into the default context"]
```

The library is fully standalone with no application-specific dependencies. It uses the NuGet SDK (`NuGet.Protocol`, `NuGet.Frameworks`, `NuGet.DependencyResolver.Core`) for package resolution and download, and .NET's `AssemblyLoadContext` (collectible) for isolation and unloading.

### Dependency Resolution

The loader resolves the dependency graph of each plugin with NuGet's restore algorithm, the dependency walker and graph analysis of `NuGet.DependencyResolver.Core`, and reads the versions and the dependency group for the host's target framework from the feeds as restore does, so a plugin gets the versions `dotnet restore` resolved when it was built:

- **A plugin package** loads in the version of its `NuGetPluginReference`, or else in the highest listed version that fits the host's target framework (see below), stable unless `IncludePrerelease`, of the first feed with one. Unlisted versions do not count, as with `dotnet add package`.
- **A dependency** resolves to the lowest version that satisfies its range, so a new release on a feed, such as a new major for `>= 4.0.0`, does not change what loads. A pre-release resolves only for a range with a pre-release bound, regardless of `IncludePrerelease`, and unlisted versions count. A newer patch, such as a security fix, loads once the plugin author raises the range and republishes the plugin, or once the host references the package, which makes it a host package, see [Dependency Classification](#dependency-classification).
- **The nearest range wins**: when a package and one of its descendants require the same package, the nearer range decides, also over the upper bound of the farther one (restore warns with NU1608).
- **Cousins**: a package required on different paths resolves to the highest of the versions these paths resolve to. The dependencies of a losing version are neither downloaded nor checked.

Resolution fails the plugin, with NuGet's dependency paths in the reason, where restore fails a build with the defaults of the .NET SDK:

- **NU1108**: a cycle, such as `A -> B -> A`.
- **NU1107**: a range the chosen version does not satisfy, such as cousins that require `[1.0.0]` and `[2.0.0]`.
- **NU1605**: a downgrade, such as `A [1.0.0]` beside `B -> A >= 2.0.0`. Restore warns, and the .NET SDK treats this warning as an error.
- **NU1106**: requests the algorithm cannot decide between, when disputed versions of two packages each lie beneath a disputed version of the other, such as dependencies on `NuGet.Packaging` 4.9.4, which depends on `NuGet.Packaging.Core`, and on the `NuGet.Packaging.Core` 5.11.6 facade, which depends on `NuGet.Packaging` 5.11.6. The legacy resolver of restore (`RestoreUseLegacyDependencyResolver`) fails the same way, while the default resolver of the .NET 10 SDK loads both in 5.11.6. A direct dependency on the higher version, here `NuGet.Packaging` 5.11.6, avoids it by the nearest range.
- A missing package.

A package version of the result must also fit the host's target framework: each of its `lib` and `ref` folders, where present, needs a folder for the target framework or a compatible one, the rule by which the loader picks the assemblies it loads from `lib`. A package without such folders fits every framework. As with restore, a later version in the range does not replace one that does not fit. Unlike restore, there is no `AssetTargetFallback`, so a .NET Framework-only package (only `lib/net4xx`), which restore accepts with warning NU1701, fails the plugin.

Two deliberate differences remain:

- **Feed order is trust order**: the first feed with a matching version decides, see [Feed resolution order](#feed-resolution-order), where restore takes the best match across all feeds.
- **Packages the host provides**, those of `HostDependencies` and those named after a shared framework assembly, are leaves: they are neither looked up nor downloaded, their dependencies are not walked, and the ranges required of them are checked by major and minor version against the host's version, also where restore would report a downgrade, see [Version Validation Rules](#version-validation-rules).

A load call lists the versions of a package once per feed, so all its plugins see the same versions. To read the dependencies of a package version on an HTTP feed, the NuGet client downloads the whole package into the user-wide NuGet HTTP cache (`NUGET_HTTP_CACHE_PATH`, `dotnet nuget locals http-cache --list` shows where), also for losing versions, and the framework check and the download read it from there. That cache lies outside `CacheDirectory`, grows with these packages and is not cleared with the plugin cache. Its entries are served for up to 30 minutes, so a package republished under the same version can load stale for that long, and after they expire a restart reads the packages from the feed again, also those the plugin cache holds. Folder feeds are read directly.

### Dependency Classification

Dependencies are classified at two stages: during resolution (Phase 1) and during assembly loading (Phase 7).

#### Resolution-time classification

During transitive dependency resolution, the resolver skips dependencies that are already known to be provided by the host. This prevents unnecessary NuGet API calls and avoids downloading packages that won't be used:

| Condition | Action |
|---|---|
| Package exists in `HostDependencyResolver` (from `DependencyContext`) | Skipped: not resolved, not downloaded |
| Package id equals the name of an assembly of the running shared framework, see [Shared framework packages](#shared-framework-packages) | Skipped: not resolved, not downloaded; see [Version Validation Rules](#version-validation-rules) |

This means the resolved dependency tree only contains the plugin itself, its private dependencies and the external host packages it requires, see [External host packages](#external-host-packages).

#### Post-resolution classification

Every dependency in the resolved tree is classified into one of three categories. The classifier checks these rules in order and uses the first match:

| Priority | Category | Condition | Where loaded |
|---|---|---|---|
| 1 | **Entry** | Package is one of the configured plugin requests | Plugin's isolated `AssemblyLoadContext` |
| 2 | **Host** | Package exists in `HostDependencyResolver` | Default `AssemblyLoadContext` (already present) |
| 3 | **Host** | `IsHostPackage` predicate returns `true` | Default `AssemblyLoadContext` (downloaded and loaded) |
| 4 | **Host** | Package discovered as host-shared (assembly attribute or plugin.json) | Default `AssemblyLoadContext` (downloaded and loaded) |
| 5 | **Isolated** | None of the above | Plugin's isolated `AssemblyLoadContext` |

#### Load-time framework assembly detection

During Phase 7, before loading each assembly into the plugin's isolated context, the loader checks whether the assembly appears in the Trusted Platform Assemblies (TPA) list. The TPA list is set by the runtime at startup and contains every assembly available in the default load context: shared framework assemblies (e.g., `Microsoft.AspNetCore.Components`, `System.Text.Json`, `Microsoft.Extensions.Caching.Memory`) and the host application's own assemblies. Resolution already skips a package named after a shared framework assembly (see [Shared framework packages](#shared-framework-packages)); this check covers the whole list and catches such an assembly in a package of another name. Such an assembly is treated as a host assembly and the plugin context falls back to the default context for it, which preserves type identity for framework types without explicit configuration.

> **Note:** In single-file or AOT-published applications, the TPA list may be unavailable. In that case, framework assemblies are treated as plugin-private, which is the safe default. Framework sharing can still be configured explicitly via `HostDependencyResolver.FromAssemblies()`.

#### External host packages

The distinction between priority 2, 3, and 4 matters at runtime:

- **deps.json host packages** (priority 2) are already loaded in the host process. They and their transitive dependencies are skipped during resolution and not downloaded; only the minimum version the plugin requires of the package itself is checked against the host's version.
- **Predicate-matched host packages** (priority 3) are *not* in the host process. They are resolved like any other dependency, marked as Host, and their assemblies are loaded into the default `AssemblyLoadContext` via a `Resolving` event hook. These are called "external host packages".
- **Discovered host-shared packages** (priority 4) behave identically to predicate-matched packages at load time. The only difference is how they were discovered (via assembly attribute or plugin.json rather than the `IsHostPackage` predicate).

The ranges plugins require of an external host package are checked against the version already loaded and across plugins, see [Version Validation Rules](#version-validation-rules).

The default context holds one version of each external host package, which every plugin that requires it uses, and `NuGetPluginDependency.Version` reports. Phase 6 loads the version that an earlier `LoadPluginsAsync` call loaded, on this or another loader in the process. Otherwise it loads the highest version that one of the plugins still loading resolved within the common range of these plugins, which with one feed is the lowest version all of them accept, since each resolves the lowest version in its range. A plugin of a later call that requires a higher minimum fails with a reason that names the version already loaded. Phase 6 selects the versions of all external host packages before it registers any: the plugins that require any package without such a version fail together, as do those of a package whose download fails, and the selection starts over without them. A plugin that is moved to a selected version also fails when it cannot use the dependencies of that version, because one of them cannot be downloaded or is private to the plugin. This holds even if the plugin would load alone with a lower version, and even if the plugin that requires the higher version fails for the same reason; a later call without that plugin can load it. Plugins that fail later, when their assemblies load, can still narrow a range. This is deterministic regardless of plugin enumeration order and dependency declaration order. With separate cache directories, a loader that reuses a version another loader loaded downloads its own copy, so its feeds must also provide that version.

A plugin that uses another version than it resolved gets the external host packages that version declares, and theirs, in their selected versions, instead of those only the version it resolved declares, and lists them in `Dependencies` and `SharedAssemblies`. The ranges of the version it resolved still count, so a plugin can fail over a dependency that only this version has.

A loaded version stays registered while a loader holds it. At the start and end of each `LoadPluginsAsync` call, a loader releases the external host packages that none of its loaded plugins requires, such as those of plugins that failed or that `UnloadPlugin` unloaded, and disposing the loader releases all of them. Once an assembly of the package is resolved into the default context, it stays loaded, and its version and those of the external host packages it depends on stay registered for the rest of the process; only a package that neither resolved an assembly nor is a dependency of one that did is forgotten when its last loader releases it.

A plugin's external host packages are loaded into the default context after its own assemblies, so their types exist before the plugin is used. A file in them that is no managed assembly, such as a native library, is skipped, as it is among the plugin's own assemblies when `VerifyReferences` is off. Any other assembly of them that fails to load fails the plugin, and the packages whose loading already started keep their version.

The dependencies of an external host package must be provided by the host or be host-shared themselves, because the shared assembly in the default context cannot resolve a package that only the plugin contexts load. This is checked for the version each plugin resolves and for the one it uses: a plugin whose external host package depends on a package that is neither host-provided nor host-shared fails with a reason that names both packages; declare the dependency host-shared too, for example with the `IsHostPackage` predicate or the plugin's `plugin.json`.

#### Host-shared discovery flow

During Phase 5, the loader discovers host-shared packages by combining all three sources:

```
For each plugin:
  a. Read plugin.json from extracted nupkg -> collect hostDependencies
For each dependency in the resolved tree:
  b. If HostIdentifier is configured: read DLL via System.Reflection.Metadata -> check for HostPackage attribute with matching value (case-insensitive)
  c. Check against IsHostPackage predicate (manual config)
Union of (a) + (b) + (c) -> classify as host
```

Steps (a), (b), and (c) are additive. A package is host-shared if any source declares it so. The existing `HostDependencyResolver` (deps.json detection) continues to handle packages the host already references. That path is unchanged and does not require discovery.

### Assembly Isolation Model

The loader uses per-plugin `AssemblyLoadContext` instances to enforce isolation, with fallback to the default context for host assemblies.

```mermaid
flowchart TB
    subgraph DefaultALC["Default AssemblyLoadContext"]
        HostApp["Host Application"]
        HostDeps["Host Dependencies\n(from deps.json)"]
        ExternalHost["External Host Packages\n(from IsHostPackage / discovery)"]
    end

    subgraph ALC_A["AssemblyLoadContext: Plugin A"]
        PluginA["Plugin A Assembly"]
        PrivateA["Plugin A Private Dependencies"]
    end

    subgraph ALC_B["AssemblyLoadContext: Plugin B"]
        PluginB["Plugin B Assembly"]
        PrivateB["Plugin B Private Dependencies"]
    end

    ALC_A -- "host types fall back to" --> DefaultALC
    ALC_B -- "host types fall back to" --> DefaultALC
```

Each plugin gets a collectible `AssemblyLoadContext` that overrides `Load()` with a three-step fallback:

1. If the assembly name is classified as host (including framework assemblies detected at load time), return `null`: this falls back to the default context, ensuring shared type identity.
2. If the assembly name matches a private dependency with a known file path, load it from the package cache.
3. Otherwise, return `null` to let the default resolution handle it.

The loader also registers a `Resolving` handler on `AssemblyLoadContext.Default` to resolve external host packages (predicate-matched or discovered packages that are not in the host's deps.json but need to be shared across all contexts).

> **Design note:** External host packages loaded into the default `AssemblyLoadContext` share static state across all plugins. This is intentional: it enables patterns like shared caches, connection pools, and singleton registrations. Plugin authors should be aware that static fields in host-shared packages are process-global.

#### Host assemblies

Loaded into the default `AssemblyLoadContext`. This category includes:

- **DependencyContext host packages**: assemblies already present in the host process (NuGet packages and project references from the host's `DependencyContext`). They and their transitive dependencies are skipped during resolution and not downloaded; only the version the plugin requires of the package itself is checked.
- **External host packages**: packages matching the `IsHostPackage` predicate or discovered as host-shared via assembly attributes and plugin.json. Downloaded from NuGet and loaded into the default context through the `Resolving` hook when a plugin that uses them loads, in one version, see [External host packages](#external-host-packages). Their transitive dependencies must be host-provided or host-shared as well.
- **Framework assemblies**: assemblies from the .NET shared framework (e.g., `Microsoft.AspNetCore.Components`, `System.Text.Json`) that appear in the Trusted Platform Assemblies (TPA) list outside the application's directory. These are detected automatically without explicit configuration, regardless of whether they have been loaded into the process yet: during resolution by package id (see [Shared framework packages](#shared-framework-packages)) and at load time by assembly name.

Host assemblies are shared across the host application and all plugins. This ensures that when a plugin implements a host-defined interface (e.g., `ISensorDevice`), the type identity is the same across all contexts.

#### Plugin-private assemblies

Loaded into an isolated, collectible `AssemblyLoadContext` per plugin. Everything not classified as a host assembly is plugin-private. Each plugin gets its own copy, enabling:

- **Independent versions**: Plugin A can use `Newtonsoft.Json 12.x` while Plugin B uses `13.x`
- **No cross-contamination**: a bug in one plugin's dependency does not affect others
- **Clean unloading**: disposing a plugin unloads its entire context

#### Plugins

Each configured plugin package forms a loading unit. The top-level package and its transitive dependencies (that are not host-classified) share one `AssemblyLoadContext`. For example, if `Sensors.App` depends on `Sensors.Core`, both are loaded in the same context so they can share types directly.

#### Target framework selection

When extracting assemblies from a `.nupkg`, the loader uses the NuGet `FrameworkReducer` to select the best matching target framework from the `lib/` folder for the running runtime version.

### Version Validation Rules

The loader checks versions in three places. Each plugin's requirements are the version ranges that its package and its transitive dependencies declare; the requirements of a version that resolution does not choose do not count.

- **deps.json host packages** (priority 2) are checked after resolution against the version in `HostDependencies`. The required version is the lower bound of a range, the highest one when several packages depend on the same host package; a range without a lower bound is not checked. The host's major and minor must be at least the required major and minor, so a plugin built against an older version loads and binds to the host's assembly, and one that requires a newer major or minor version fails with a `NuGetPluginHostConflict` per package. The patch is ignored and upper bounds are not checked.

  | Example | Result |
  |---|---|
  | Plugin needs `12.0.3`, host has `13.0.4` | OK |
  | Plugin needs `1.2.5`, host has `1.2.0` | OK |
  | Plugin needs `1.4.0`, host has `1.3.0` | Conflict |
  | Plugin needs `2.0.0`, host has `1.3.0` | Conflict |
  | Plugin needs `[9.0.0, 9.1.0)`, host has `9.1.0` | OK, the upper bound is not checked |

- **Shared framework packages** are checked during resolution by the same rule against the framework assembly's version, see [Shared framework packages](#shared-framework-packages) for its fallback for self-contained, single-file and AOT applications. A violation fails the plugin with a dependency resolution failure that names both versions. A package in `HostDependencies` that the framework also provides is checked by the deps.json rule against its `HostDependencies` version.

- **External host packages** (priority 3 and 4) are not in the host's dependency map, so they are not checked against it. After the host-shared discovery (Phase 5), the loader collects the version ranges that all plugins require of each of them. When an earlier `LoadPluginsAsync` call, on this or another loader, loaded the package, the loaded version cannot change: a plugin with a range that excludes it fails with a `NuGetPluginHostConflict` per such range, whose `HostVersion` is the loaded version. The loader computes the common subset of the other plugins' ranges with `VersionRange.CommonSubSet()`. When a package has none (e.g., one plugin needs `>= 2.0.0` and another `< 2.0.0`), every plugin that requires it fails with a `NuGetPluginRangeConflict`, including one whose own dependencies require disjoint ranges where the nearest range wins. Disjoint ranges of cousins already fail its dependency resolution (NU1107). See [External host packages](#external-host-packages) for the version that loads.

> **Why the minimum major and minor:** An older requirement binds to the host's newer assembly, and a transitive library's lower bound is often a floor well below the host's version. A newer minor may use APIs the host's version lacks. A plugin built against an older major can still use an API the host's newer major removed; [Reference Verification](#reference-verification) catches that at load time when `VerifyReferences` is on.

### Namespace Organization

The library is organized into sub-namespaces by responsibility:

| Namespace | Contents |
|---|---|
| `Namotion.NuGet.Plugins` | Root types: `NuGetPluginLoadResult`, `NuGetPluginFailure`, `NuGetPluginConflict`, `NuGetPackageMetadata`, `NuGetPluginDependency`, `PackageNotFoundException`, `NuGetDependencyClassification`, `NuGetPackageNameMatcher`, `NuGetVersionCompatibility` |
| `Namotion.NuGet.Plugins.Configuration` | Options, configuration, and feed types: `NuGetPluginLoaderOptions`, `HostDependencyResolver`, `NuGetFeed`, `NuGetPluginReference` |
| `Namotion.NuGet.Plugins.Loading` | Loader and plugin types: `NuGetPluginLoader`, `NuGetPlugin` |
| `Namotion.NuGet.Plugins.Repository` | NuGet feed access: `INuGetPackageRepository`, `NuGetPackageRepository`, `CompositeNuGetPackageRepository`, `NuGetPackage`, `NuGetPackageDownload` |
| `Namotion.NuGet.Plugins.Resolution` | Internal dependency graph resolution: `DependencyGraphResolver`, `DependencyNode`, `FeedDependencyProvider`, `HostPackageProvider`, `HostPackageVersionResolver`, `TrustedPlatformAssemblies`, `ErrorRecordingLogger` |

## API Reference

### NuGetPluginLoader (`Namotion.NuGet.Plugins.Loading`)

The main entry point. Implements `IDisposable`.

| Member | Description |
|---|---|
| `NuGetPluginLoader(options, logger?)` | Constructor. Logger is optional and defaults to `NullLogger`. |
| `LoadPluginsAsync(plugins, cancellationToken)` | Resolves, validates, downloads, and loads the given plugin requests. Returns `NuGetPluginLoadResult`. |
| `LoadedPlugins` | All currently loaded plugins. |
| `GetTypes<T>()` | Finds all concrete types assignable to `T` across all loaded plugins. |
| `GetTypes(predicate)` | Finds all types matching a predicate across all loaded plugins. |
| `UnloadPlugin(plugin)` | Unloads a specific `NuGetPlugin`. Returns `true` if found and unloaded. |
| `Dispose()` | Unloads all plugins and removes the default context resolving hook. |

### NuGetPluginReference (`Namotion.NuGet.Plugins.Configuration`)

```csharp
public record NuGetPluginReference(
    string PackageName,
    string? Version = null);
```

- `PackageName`: the NuGet package ID.
- `Version`: the desired version (optional; resolves to latest if null, see [Dependency Resolution](#dependency-resolution)).

### NuGetPluginLoadResult (`Namotion.NuGet.Plugins`)

| Member | Description |
|---|---|
| `Success` | `true` if there are no failures. |
| `LoadedPlugins` | Plugins that loaded successfully (`IReadOnlyList<NuGetPlugin>`). |
| `Failures` | Plugins that failed, with reasons and optional conflict details. |

### NuGetPlugin (`Namotion.NuGet.Plugins.Loading`)

Represents one loaded plugin and its private dependencies. Implements `IDisposable`.

| Member | Description |
|---|---|
| `PackageName` | The NuGet package ID. |
| `PackageVersion` | The resolved version that was loaded. |
| `Metadata` | Package metadata extracted from the nuspec (`NuGetPackageMetadata`). |
| `Nuspec` | The raw nuspec as an `XDocument?`, for fields not covered by `Metadata`. |
| `PluginManifest` | The parsed `plugin.json` as a `JsonElement?`, or null if absent. |
| `Dependencies` | Classified dependencies for this plugin (`IReadOnlyList<NuGetPluginDependency>`). |
| `PackageDirectory` | The folder the plugin package was unpacked to (`string?`). |
| `Assemblies` | All assemblies loaded in this plugin's context. |
| `SharedAssemblies` | The assemblies of the plugin's external host packages, loaded into the default context. |
| `GetTypes<T>()` | Finds concrete types assignable to `T` within this plugin. |
| `GetTypes(predicate)` | Finds types matching a predicate within this plugin. |
| `Dispose()` | Unloads the plugin's `AssemblyLoadContext`. |

### NuGetPackageMetadata (`Namotion.NuGet.Plugins`)

Common nuspec fields as strongly-typed properties. Populated by parsing the nuspec from the extracted nupkg at load time.

```csharp
public record NuGetPackageMetadata
{
    public string Title { get; init; }
    public string Description { get; init; }
    public string Authors { get; init; }
    public string? IconUrl { get; init; }
    public string? ProjectUrl { get; init; }
    public string? LicenseUrl { get; init; }
    public IReadOnlyList<string> Tags { get; init; }
}
```

For fields not covered by `NuGetPackageMetadata`, use `NuGetPlugin.Nuspec` which provides the full nuspec as an `XDocument`.

### NuGetPluginDependency (`Namotion.NuGet.Plugins`)

Surfaces the dependency classification that the loader computes internally.

```csharp
public record NuGetPluginDependency
{
    public required string PackageName { get; init; }
    public required string Version { get; init; }
    public required NuGetDependencyClassification Classification { get; init; }
    public string? PackageDirectory { get; init; } // unpacked folder; null for packages the host or the shared framework provides
}
```

### NuGetDependencyClassification (`Namotion.NuGet.Plugins`)

```csharp
public enum NuGetDependencyClassification
{
    Host,       // Loaded into the default (host) assembly context
    Entry,      // A top-level plugin package in its own assembly context
    Isolated    // A transitive dependency in the plugin's isolated context
}
```

### NuGetPluginLoaderOptions (`Namotion.NuGet.Plugins.Configuration`)

| Property | Type | Default | Description |
|---|---|---|---|
| `Feeds` | `IReadOnlyList<NuGetFeed>` | `[NuGetFeed.NuGetOrg]` | NuGet package sources to search, in priority order |
| `IsHostPackage` | `Func<string, bool>?` | `null` | Predicate that determines whether a package should be loaded as a host assembly |
| `HostDependencies` | `HostDependencyResolver?` | `null` | Host dependency map; the packages in it are provided by the host, skipped during resolution and version-checked |
| `HostIdentifier` | `string?` | `null` | Host identifier for matching assembly-level host package attributes. When null, attribute discovery is skipped. |
| `CacheDirectory` | `string?` | `null` | Local directory for downloaded packages (auto-generated temp dir if null) |
| `IncludePrerelease` | `bool` | `false` | Whether a plugin package without a version may load a pre-release as its latest version; dependencies follow their ranges, see [Dependency Resolution](#dependency-resolution) |
| `VerifyReferences` | `bool` | `false` | Whether each plugin's assemblies are checked before loading and a plugin whose references do not resolve is rejected, see [Reference Verification](#reference-verification) |

### HostDependencyResolver (`Namotion.NuGet.Plugins.Configuration`)

Uses `Microsoft.Extensions.DependencyModel` to read dependency information. Both NuGet packages and project references are included in the host dependency map.

| Member | Description |
|---|---|
| `FromDepsJson()` | Uses `DependencyContext.Default` to read the running application's dependencies (recommended). |
| `FromDepsJson(assembly)` | Uses `DependencyContext.Load(assembly)` to read a specific assembly's dependencies. |
| `FromDepsJson(path)` | Reads a deps.json file at the specified path using `DependencyContextJsonReader`. |
| `FromAssemblies(assemblies)` | Builds from loaded `Assembly` objects. |
| `FromAssemblies(tuples)` | Builds from explicit `(string Name, Version Version)` tuples. |
| `Dependencies` | All known host packages and their versions. |
| `Contains(packageName)` | Whether the host has this package. |
| `GetVersion(packageName)` | Gets the host's version of a package, or null. |

### NuGetFeed (`Namotion.NuGet.Plugins.Configuration`)

| Member | Description |
|---|---|
| `NuGetFeed(name, url, apiKey?)` | Constructor. |
| `NuGetFeed.NuGetOrg` | Pre-configured feed for `https://api.nuget.org/v3/index.json`. |
| `Name` | Display name. |
| `Url` | NuGet V3 service index URL or local folder path. |
| `ApiKey` | Optional authentication token. |

## Future Enhancements

The following features are not yet implemented but may be added in future versions:

- **Package signature verification**: validate NuGet package signatures to ensure packages haven't been tampered with.
- **Additional authentication schemes**: support for bearer tokens and other credential types beyond API keys.
- **Concurrent plugin loading**: parallel resolution and download of independent plugins.
- **Package extraction cancellation**: `CancellationToken` support during package extraction.
- **Native library support**: override `LoadUnmanagedDll` in `PluginAssemblyLoadContext` to resolve native libraries from `runtimes/{rid}/native/` folders inside NuGet packages, enabling plugins with native dependencies (e.g., SkiaSharp, SQLite).
- **Satellite assembly support**: resolve culture-specific resource assemblies from `lib/{tfm}/{culture}/` folders for plugins that ship localized translations.
