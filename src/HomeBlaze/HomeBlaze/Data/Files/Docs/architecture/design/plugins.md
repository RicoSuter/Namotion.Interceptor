---
title: Plugin System
navTitle: Plugins
status: Implemented
---

# Plugin System Design

Everything in HomeBlaze is a subject, and a plugin is simply a NuGet package that provides subject types. Connectors, agents, document stores, device subjects, UI components, and business logic are all delivered as plugins.

## What a Plugin Provides

One or more `[InterceptorSubject]` classes. That is the only contract.

| Role             | Example                                                            |
|------------------|--------------------------------------------------------------------|
| Device connector | An OPC UA client subject with `[SourcePath]` properties            |
| Protocol server  | An MQTT or OPC UA server subject exposing the graph                |
| AI agent         | A `BackgroundService` subject with LLM integration                 |
| Document store   | A storage subject managing files                                   |
| Dashboard        | A subject with `[SubjectEditor(typeof(...))]` for custom Blazor UI |
| Business logic   | A subject with `[Operation]` methods and `[Derived]` properties    |
| Domain model     | A domain-specific subject (Press, Motor, Thermostat)               |

Plugins can also include Blazor UI components (widgets, editors, setup forms) associated with their subjects via `[SubjectComponent]` attributes.

## Plugin Loading Modes

### Build-time (compiled in)

Core plugins are standard NuGet `<PackageReference>` entries. Their assemblies are part of the host application and loaded into the default `AssemblyLoadContext`.

### Runtime (dynamic)

External plugins are resolved and loaded at startup using the standalone `Namotion.NuGet.Plugins` library. This library is general-purpose with no HomeBlaze dependency. See its [README](../../../../../../Namotion.NuGet.Plugins/README.md) for full API documentation, usage examples, and configuration reference.

The runtime loader handles:
- Transitive dependency resolution via NuGet API
- Dependency classification (host vs plugin-private)
- Semantic version compatibility validation
- Per-plugin-group `AssemblyLoadContext` isolation
- Local folder feeds (NuGet SDK resolves from directory paths natively)

## HomeBlaze-Specific Architecture

### Configuration (`Files/Plugins.json`)

Plugin configuration lives in `Files/Plugins.json`, relative to the data folder. The path can be overridden via the `PluginConfigurationPath` setting in `appsettings.json`. See [Configuration](../../administration/configuration.md#pluginconfigurationpath) for how relative feed URLs and the cache directory inside the file resolve.

Because `Plugins.json` is also a subject configuration file, it includes a `$type` discriminator so the subject system can deserialize it as a `PluginManager`:

```json
{
  "$type": "HomeBlaze.Plugins.PluginManager",
  "feeds": [
    { "name": "local", "url": "Plugins" }
  ],
  "hostIdentifier": "HomeBlaze",
  "hostPackages": [],
  "cacheDirectory": null,
  "plugins": [
    { "packageName": "MyCompany.SamplePlugin1.HomeBlaze", "version": "1.0.0" },
    { "packageName": "MyCompany.SamplePlugin2.HomeBlaze", "version": "1.0.0" }
  ]
}
```

Feeds can be remote NuGet V3 service index URLs or local folder paths. In the example above, the `"local"` feed points to a `Plugins` directory relative to the application, where `.nupkg` files are placed at build time. The NuGet SDK resolves packages from local directories natively. The `hostPackages` array is empty because host-shared packages are now discovered automatically (see [Host-Shared Package Discovery](#host-shared-package-discovery) below). The `cacheDirectory` is `null`, meaning a temporary directory is used and plugins are re-downloaded on each restart; set it to a stable path to cache packages across restarts.

| Field | Purpose |
|-------|---------|
| `$type` | Subject type discriminator for `PluginManager` |
| `feeds` | NuGet package sources (remote URLs or local folder paths), tried in order |
| `hostIdentifier` | Host identifier for assembly attribute matching (required for automatic discovery via attributes) |
| `hostPackages` | Manual override patterns for shared contract assemblies loaded into the default context (typically empty when using automatic discovery) |
| `cacheDirectory` | Local directory for caching downloaded plugin packages (null = temporary directory, re-downloaded on restart, and `Clear cache` is disabled) |
| `plugins` | Plugin packages to load by name and optional version from the configured feeds |

### Subject Model

The plugin system uses two subjects in the `HomeBlaze.Plugins` namespace:

**PluginManager** -- owns plugin configuration and runtime state. Implements `IConfigurable` so it can be deserialized from `Plugins.json` via the `$type` discriminator. Its `[Configuration]` properties (`Plugins`, `Feeds`, `HostIdentifier`, `HostPackages`, `CacheDirectory`) are persisted. Its `Clear cache` operation needs a cache folder that was configured at startup. Its `[State]` property `LoadedPlugins` is a `Dictionary<string, Plugin>` keyed by package name, populated at startup from `PluginLoader`.

**Plugin** (in `HomeBlaze.Plugins`) -- represents a loaded plugin. Has `[State]` properties (`Name`, `Version`, `Description`, `Authors`, `IconUrl`, `Tags`, `Assemblies` (string[]), `HostDependencies`, `PrivateDependencies`, `Status`, `StatusMessage`), `[Derived]` properties (`Title`, `IconName`, `IconColor`), and a parameterless `[Operation] RemovePlugin()` that uses `this.Name`. Holds a reference to its parent `PluginManager`.

DTOs (`PluginEntry`, `PluginFeedEntry`) also live in the `Models` namespace.

### Assembly Isolation

Each plugin package and its private dependencies are loaded into a dedicated `AssemblyLoadContext`. Assemblies classified as "host" (from the host's `deps.json`, automatic discovery, or matching `HostPackages` patterns) are loaded into the default context so that types are shared between host and all plugins.

```mermaid
graph TD
    subgraph "Default AssemblyLoadContext"
        HOST["Host assemblies<br/>(HomeBlaze, Namotion.Interceptor, ...)"]
        ABS["External host packages<br/>(MyCompany.Abstractions,<br/>discovered via attribute/plugin.json/config)"]
    end

    subgraph "Plugin: MyCompany.SamplePlugin1.HomeBlaze"
        SAMPLEUI["MyCompany.SamplePlugin1.HomeBlaze<br/>(Blazor UI)"]
        SAMPLE["MyCompany.SamplePlugin1<br/>(headless, private dependency)"]
        BOGUS["Bogus<br/>(private dependency)"]
    end

    subgraph "Plugin: MyCompany.SamplePlugin2.HomeBlaze"
        SAMPLE2UI["MyCompany.SamplePlugin2.HomeBlaze<br/>(Blazor UI)"]
        SAMPLE2["MyCompany.SamplePlugin2<br/>(headless, private dependency)"]
    end

    SAMPLEUI -->|"fallback"| HOST
    SAMPLEUI -->|"fallback"| ABS
    SAMPLEUI --> SAMPLE
    SAMPLE --> BOGUS
    SAMPLE2UI -->|"fallback"| HOST
    SAMPLE2UI -->|"fallback"| ABS
    SAMPLE2UI --> SAMPLE2
```

This model ensures that when a plugin implements a host-defined interface (e.g., `ITemperatureSensor`), the type identity is shared. Plugin-private dependencies are fully isolated -- different plugins can use different versions of the same library without conflict.

### Reference Verification

HomeBlaze turns on the loader's `VerifyReferences` option (`PluginConfiguration.ToLoaderOptions`). Its assemblies all carry version 1.0.0 across releases, so the runtime binds a plugin built against any HomeBlaze release, earlier or later, to the running one, and a plugin that uses a member HomeBlaze no longer has would otherwise load and fail only when that code first runs. With the check on, such a plugin fails while loading, is not loaded, and its reason lists the references that do not resolve. See [Reference Verification](../../../../../../Namotion.NuGet.Plugins/README.md#reference-verification) in the loader's README for what is checked and its limits.

### Bootstrap Sequence

Plugin loading happens before the subject system starts, because configuration deserialization references subject types from plugins.

```mermaid
sequenceDiagram
    participant App as HomeBlaze Startup
    participant DI as DI Container
    participant PLS as PluginLoader
    participant TP as TypeProvider
    participant RM as RootManager

    App->>DI: Build service provider<br/>(TypeProvider, SubjectTypeRegistry as singletons)
    Note over App: Early-read Files/Plugins.json<br/>from the data folder
    App->>PLS: Load plugins from Files/Plugins.json
    PLS->>PLS: NuGetPluginLoader.LoadPluginsAsync()
    PLS-->>PLS: Resolve, classify, validate, download, load
    App->>TP: TypeProvider.AddAssembly(PluginManager assembly)
    loop For each loaded plugin group
        PLS->>TP: TypeProvider.AddAssembly(assembly)
    end
    Note over TP: Subject types from plugins<br/>now discoverable
    App->>RM: Start RootManager
    RM->>RM: Deserialize Root.json and Plugins.json<br/>using SubjectTypeRegistry<br/>(includes plugin types)
    RM->>RM: Instantiate subjects from config<br/>(PluginManager reads results from PluginLoader)
    Note over RM: Connectors activate, state flows
```

The key ordering constraints:
1. **Build DI** -- `TypeProvider`, `SubjectTypeRegistry`, and `PluginLoader` are registered as singletons
2. **Load plugins** -- `PluginLoader` resolves, downloads, and loads plugins after `app.Build()` but before hosted services start
3. **Register types** -- Plugin assemblies are fed to `TypeProvider` so `SubjectTypeRegistry` discovers their `[InterceptorSubject]` types
4. **Deserialize config** -- `RootManager` deserializes `Root.json` and `Plugins.json` using the now-complete type registry. `PluginManager` reads already-loaded results from `PluginLoader`

### PluginLoader

`PluginLoader` is a core DI service (not a subject) that bridges `Namotion.NuGet.Plugins` and HomeBlaze. It reads `Files/Plugins.json` via `PluginConfiguration.LoadFrom()`, initializes `HostDependencyResolver.FromDepsJson()` (which uses `DependencyContext.Default` to detect host assemblies including both NuGet packages and project references), passes `hostPackages` patterns from the JSON config to the loader, and exposes the `NuGetPluginLoader` instance so `PluginManager` can read loaded plugin state at deserialization time.

### Sample Plugins

The sample plugins demonstrate the recommended headless/UI separation pattern and the host-shared package discovery mechanism:

- **`MyCompany.Abstractions`** -- a shared contract package defining the `IMyDevice` interface. Declares itself as host-shared via `[assembly: AssemblyMetadata("Namotion.NuGet.Plugins.HostPackage", "HomeBlaze")]`, so the loader automatically loads it into the default `AssemblyLoadContext` without any manual `HostPackages` configuration.
- **`MyCompany.SamplePlugin1`** -- a headless library containing a temperature sensor device subject that generates fake sensor data using the Bogus library. Implements `IMyDevice` from `MyCompany.Abstractions`. This package has no Blazor or UI dependencies.
- **`MyCompany.SamplePlugin1.HomeBlaze`** -- a Razor SDK project containing Blazor UI components (widget and edit components) for the sample temperature sensor. It references `MyCompany.SamplePlugin1` as a dependency and includes a `plugin.json` declaring `hostDependencies`.
- **`MyCompany.SamplePlugin2`** -- a second headless library containing a light sensor device subject. Also implements `IMyDevice`.
- **`MyCompany.SamplePlugin2.HomeBlaze`** -- a Razor SDK project containing Blazor UI components for the light sensor. Follows the same pattern as plugin 1.

All projects produce `.nupkg` files on build via `GeneratePackageOnBuild`. Listing `MyCompany.SamplePlugin1.HomeBlaze` in `Plugins.json` transitively pulls in `MyCompany.SamplePlugin1` and `MyCompany.Abstractions`. The development `Data/Files/Plugins.json` loads both sample plugins from a local folder feed pointing to the `Plugins` directory. Because both plugins share `MyCompany.Abstractions` in the default context, type identity is preserved -- `IMyDevice` is the same type across all plugins.

### Static Files

A plugin's styles and scripts are served from its loaded package at `_content/{package}/{path}`, the URL the same files have when the Razor class library is referenced at build time. A component therefore works unchanged in both loading modes, for example a JavaScript module imported with `import("./_content/MyCompany.SamplePlugin1.HomeBlaze/SampleDevice1Widget.razor.js")`.

- **What is served**: only the files in the `staticwebassets` folder of the plugin package itself (`PluginStaticAssets`). Files of its isolated dependencies are not served, and a warning is logged when such a dependency has any. A path that is rooted, holds a backslash, has a segment starting with a dot or leaves the folder is answered with 404.
- **Host files win**: `MapStaticAssets` maps the files of the host with literal routes, which take precedence over the plugin route `_content/{package}/{**path}`, so a plugin cannot replace a file of the host.
- **Scoped styles**: the page head links the scoped style bundle (`*.bundle.scp.css`) of every loaded plugin package, after the style sheets of the host. `PluginStyleSheets` renders the links through `HeadContent` when a page loads, so a plugin that is loaded or removed later is styled after the next reload. A page or component that renders its own `HeadContent` hides the links while it is shown, because the head shows only the most recently rendered one.
- **Caching**: the files are not fingerprinted. They are served with `Cache-Control: no-cache`, a weak ETag and `Last-Modified`, so the browser revalidates them and gets the current files on the next page load. Every response has `X-Content-Type-Options: nosniff`.

The Razor SDK packs the files of `wwwroot`, the scoped style bundle and the `.razor.js` modules into the `staticwebassets` folder of the package, taking them from the static web assets manifest that the build writes. `dotnet pack --no-build` reads the manifest of the configuration it packs, which is Release by default, while a plain `dotnet build` writes only the Debug one, so it fails or packs the files of an older Release build. Pass the same `-c` to both commands, or let `dotnet pack` build. A project with `GeneratePackageOnBuild`, such as the sample plugins, packs through `dotnet build` instead, because its `dotnet pack` does not build.

### Installing and Updating a Plugin

Plugins support unload and reload but not hot-reload. HomeBlaze restarts to pick up plugin changes. Relative feed and cache paths in `Plugins.json` resolve against the application folder, not the data folder, so in a container use absolute paths below `/data`, which the volume keeps across restarts. A new installation lists only nuget.org, so add the local feed and the cache folder once. This `Plugins.json` loads plugins from a local feed folder, falls back to nuget.org for dependencies that are not in the folder, and caches the packages in a subfolder of the local feed:

```json
{
  "$type": "HomeBlaze.Plugins.PluginManager",
  "feeds": [
    { "name": "local", "url": "/data/Plugins" },
    { "name": "nuget.org", "url": "https://api.nuget.org/v3/index.json" }
  ],
  "hostIdentifier": "HomeBlaze",
  "hostPackages": [],
  "cacheDirectory": "/data/Plugins/.cache",
  "plugins": [
    { "packageName": "MyCompany.SamplePlugin1.HomeBlaze", "version": "1.0.0" }
  ]
}
```

Use a cache folder that holds only the plugin cache. `Clear cache` deletes only the unpacked packages in it, the `{id}/{version}` folders that hold a `.nuspec`, and keeps anything else. The cache folder must not be a filesystem root, a feed folder or a folder that contains one; a folder inside or beside a feed is fine.

To pack a plugin, run `dotnet pack -c Release -p:IsPackable=true -p:LibraryPackageVersion=<release>` and let it build. `<release>` is the version of the HomeBlaze release that the installation runs, or for an edge build the latest release when it was built, for example `0.11.0`. The package then requires the `Namotion.Interceptor` libraries in this version; without it the package requires 1.0.0, which a published HomeBlaze image refuses. Set the version of the plugin itself in its project files, because one on the command line would also apply to the HomeBlaze packages it depends on. A project with `GeneratePackageOnBuild`, such as the sample plugins, packs through `dotnet build` instead. Do not add `--no-build` after a normal `dotnet build`, because the package then loses the static files (see [Static Files](#static-files)). Copy the resulting `.nupkg` into the feed folder, `data/Plugins` next to the compose file and `/data/Plugins` in the container, together with your own packages it depends on that no remote feed serves, such as `MyCompany.SamplePlugin1` and `MyCompany.Abstractions` for the sample.

The private packages of a plugin, the ones it loads into its own context, must be in a feed: your own packages in the feed folder and public ones such as `Bogus`, which the sample needs, from nuget.org. So must shared contract packages that HomeBlaze does not contain, such as `MyCompany.Abstractions`, also when a `hostPackages` pattern matches them. Packages of the .NET shared framework, such as `Microsoft.Extensions.Hosting.Abstractions` or `Microsoft.AspNetCore.Components.Web`, and packages of HomeBlaze, such as `HomeBlaze.Abstractions` or `MudBlazor`, come from the running application and need not be in a feed. A plugin built against an older version of a framework package loads; one that requires a newer major or minor version than the running framework provides fails with a reason that names both versions.

To update a plugin:

1. Copy the new package into `data/Plugins`. When its version changed, set the new version in `Plugins.json`.
2. When the package was rebuilt with the same version, run `Clear cache` on the plugin manager, which deletes the unpacked packages at the next start. The cache keeps one folder per package version, so a rebuilt package with an unchanged version is ignored until the cache is cleared. A new version gets its own folder, so it needs no `Clear cache`; clearing the cache then only frees the space the old versions take.
3. Run `Shut down` on the Installation subject, or restart the application another way.

`Shut down` is only available in a container; see [Restart policy and plugins](../../administration/installation.md#restart-policy-and-plugins) for the restart policy it needs.

### Host-Shared Package Discovery

Plugin dependencies that need to be shared across plugins (e.g., contract/abstractions packages) must be loaded into the default `AssemblyLoadContext` to preserve type identity. The loader discovers host-shared packages through three complementary mechanisms:

1. **Assembly attribute** -- The contract package author adds `[assembly: AssemblyMetadata("Namotion.NuGet.Plugins.HostPackage", "HomeBlaze")]`. The value is a host identifier; the loader only recognizes this attribute when `HostIdentifier` is configured in the options and the attribute value matches (case-insensitive). The loader detects this via `System.Reflection.Metadata` without loading the assembly into any context.
2. **`plugin.json` manifest** -- The plugin author includes a `plugin.json` file in the nupkg root with a `hostDependencies` array listing packages that should be host-shared. This is useful when the contract author has not added the attribute.
3. **`HostPackages` configuration** -- The host author lists glob patterns in the loader options as a manual fallback.

These three sources are additive -- a package is host-shared if any source declares it so. See the [Namotion.NuGet.Plugins README](../../../../../../Namotion.NuGet.Plugins/README.md) for full details on each mechanism.

> **Note:** UI libraries like MudBlazor are automatically detected as host dependencies when the host application references them (they appear in the host's `deps.json`). Such packages are skipped during resolution, and a plugin that requires a newer major or minor version than the host has (e.g., MudBlazor 9.2 when the host uses 9.0) fails at load time with a reason that names both versions. A plugin built against an older major (e.g., MudBlazor 8 when the host uses 9) passes this check and fails the [reference verification](#reference-verification) when it uses an API the host's version lacks.

## Key Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Plugin contract | Subject types only | Everything is a subject -- no separate plugin interfaces |
| Distribution | NuGet packages | Standard .NET ecosystem, versioning, feeds |
| Loading modes | Build-time + runtime | Core compiled in, extensibility via dynamic loading |
| Bootstrap | DI service + subject | `PluginLoader` loads before subjects; `PluginManager` reflects state after deserialization |
| Configuration | `Files/Plugins.json` with `$type` | Subject config file co-located with other data files |
| Assembly isolation | Per-plugin-group `AssemblyLoadContext` | Isolates plugins while sharing host types via default context |
| Dependency resolution | Eager transitive with validation | Full dependency tree resolved before loading, semver validated |
| Version conflicts | Fail-fast for host conflicts | Inconsistent default context is unsafe; plugin failures are isolated |
| Runtime loader | `Namotion.NuGet.Plugins` (standalone) | General-purpose, no HomeBlaze dependency |
| Plugin updates | Restart (no hot-reload) | Simplifies lifecycle |
| Host-shared discovery | Automatic via attribute + plugin.json + manual config | Three complementary actors (contract author, plugin author, host author) can declare packages as host-shared; manual config becomes a fallback, not the primary mechanism |

## Planned

### Runtime Plugin Unload/Reload

Currently plugins require an application restart to pick up changes. Runtime unloading is planned but involves several challenges beyond assembly unloading:

1. **Assembly unloading** -- `NuGetPluginLoader.UnloadPlugin()` already supports unloading the plugin's `AssemblyLoadContext`. However, host-shared assemblies loaded into the default context cannot be unloaded.
2. **Subject instance lifecycle** -- When a plugin is unloaded, subject instances created from plugin types are still live in the object graph. These must either be removed from the graph entirely, or converted to JSON/proxy subjects that preserve their state without requiring the original type. This is similar to how HomeBlaze handles subjects whose types are not (yet) available.
3. **Reload sequence** -- After unloading, the updated plugin version must be downloaded, loaded into a fresh `AssemblyLoadContext`, and subject instances re-created from the preserved state.
4. **UI invalidation** -- Blazor components from the old plugin must be replaced or removed when the plugin is unloaded.
5. **Navigation menu** -- the shared navigation menu (`NavigationTreeService`) treats page components and browsability as fixed after startup and rebuilds only on property and structure changes. Loading or unloading a plugin at run time must mark it stale, or pages of the plugin's types stay missing from, or linger in, the sidebar and the top bar. Marking it stale must also drop the kept navigation structure, not only schedule a build, because whether a type is browsable or has a page component is kept with it until the graph structure changes. See [Navigation](navigation.md#kept-structure).
