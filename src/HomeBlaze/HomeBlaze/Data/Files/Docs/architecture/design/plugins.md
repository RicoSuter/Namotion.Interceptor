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

External plugins are resolved and loaded at runtime by plugin provider subjects (see [Plugin Providers](#plugin-providers)) using the standalone `Namotion.NuGet.Plugins` library. This library is general-purpose with no HomeBlaze dependency. See its [README](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.NuGet.Plugins/README.md) for full API documentation, usage examples, and configuration reference.

The runtime loader handles:
- Transitive dependency resolution via NuGet API
- Dependency classification (host vs plugin-private)
- Semantic version compatibility validation
- Per-plugin-group `AssemblyLoadContext` isolation
- Local folder feeds (NuGet SDK resolves from directory paths natively)

## HomeBlaze-Specific Architecture

### Plugin Providers

A plugin provider is a subject that loads plugin assemblies at runtime and adds them to the `TypeProvider`. HomeBlaze ships one provider type, `NuGetPluginProvider`, and its instances are ordinary JSON subject files that can live anywhere in the subject tree. There is no fixed configuration path: every `NuGetPluginProvider` in the tree loads its plugins when it starts. The container seed ships one provider as `Files/Plugins.json` (see [Configuration](#configuration)). Several providers can coexist (see [Multiple Providers](#multiple-providers)).

### Configuration

A new container data folder starts with this `Files/Plugins.json`, which uses nuget.org as its only feed and loads no plugins yet:

```json
{
  "$type": "HomeBlaze.Plugins.NuGetPluginProvider",
  "feeds": [
    { "name": "nuget.org", "url": "https://api.nuget.org/v3/index.json" }
  ],
  "hostPackages": [],
  "hostIdentifier": "HomeBlaze",
  "plugins": []
}
```

Plugins are added with the provider's `Add Plugin` operation or by listing them in `plugins`. The `hostPackages` array is empty because host-shared packages are discovered automatically (see [Host-Shared Package Discovery](#host-shared-package-discovery) below).

When running from source, the data folder `src/HomeBlaze/HomeBlaze/Data` has a `Files/Plugins.json` with an additional `local` feed whose URL `../Plugins` is a folder path relative to the data folder. It points to `src/HomeBlaze/HomeBlaze/Plugins`, where the sample plugin builds place their `.nupkg` files, and the file loads both [sample plugins](#sample-plugins) from there.

| Field | Purpose |
|-------|---------|
| `$type` | `HomeBlaze.Plugins.NuGetPluginProvider` |
| `feeds` | NuGet package sources, tried in order. Each entry has a `name`, a `url` and an optional `apiKey`. The URL is a NuGet V3 service index, an absolute folder path, a `file:` URI, or a folder path relative to the data folder. A provider uses only the feeds listed here and never adds nuget.org on its own: without a feed, with a list that cannot be read or with an entry without a `url`, its plugins fail with a reason that says what to add. This also applies to a change of the file while HomeBlaze runs, except that a load that runs already finishes with the feeds it started with. The names in the file are lower-case, a page block uses `Name`, `Url` and `ApiKey`. |
| `hostIdentifier` | Host identifier for assembly attribute matching (required for automatic discovery via attributes) |
| `hostPackages` | Manual override patterns for shared packages (contracts, subjects, UI) loaded into the default context (typically empty when using automatic discovery) |
| `cacheDirectory` | Folder for downloaded plugin packages. A relative path resolves against the data folder; empty or missing means `Plugins/Cache`. Keep it out of every storage folder, such as `Files`: packages are unpacked before they are checked, so their JSON files would become subjects and their other files would be served. |
| `plugins` | Plugin packages to load by `packageName` and optional `version` from the configured feeds |

See [Configuration](../../administration/configuration.md#data-folder) for the data folder layout.

The `apiKey` of a feed is not moved to `Secrets.json`. It stays in the provider's file as plain text, so protect that file and its backups like a password. Where the content of a page is shown to agents and MCP clients, the key is hidden.

### Upgrading from the Plugin Manager

A `Plugins.json` from an earlier version has the `$type` `HomeBlaze.Plugins.PluginManager`, a type that no longer exists. After the upgrade it shows as a placeholder that names the new type, and loads no plugins:

1. Open the raw JSON editor of the placeholder, or the file on disk.
2. Change `$type` to `HomeBlaze.Plugins.NuGetPluginProvider`.
3. Remove `"cacheDirectory": "PluginsCache"`, so that packages are kept in the default `Plugins/Cache`.
4. Check `feeds`: relative folders now resolve against the data folder instead of the application folder, and a file without feeds needs `{ "name": "nuget.org", "url": "https://api.nuget.org/v3/index.json" }`, which was the default before.
5. Save. The plugins load right away, and the subjects of their types replace their placeholders.
6. Stop and start a running OPC UA server, because it does not add subjects that arrive after its start (see [Known Limitations](#known-limitations)).

The setting `PluginConfigurationPath` no longer exists. While it is still set, HomeBlaze logs a warning at the start: move the file it names into `Files`, set its `$type` to `HomeBlaze.Plugins.NuGetPluginProvider`, which that file did not need, follow steps 3 to 6 and remove the setting. Unlike before, the file must be plain JSON without comments and trailing commas, which also goes for an existing `Files/Plugins.json`.

### Subject Model

The plugin system uses two subjects in the `HomeBlaze.Plugins` namespace:

**NuGetPluginProvider** loads the configured packages and shows their state. It is a hosted subject (`BackgroundService`) that implements `IConfigurable`. Its `[Configuration]` properties (`Feeds`, `HostPackages`, `HostIdentifier`, `CacheDirectory`, `Plugins`) are persisted to its JSON file. Its `[State]` properties are `LoadedPlugins`, a `Dictionary<string, Plugin>` keyed by package name, and `IsRestartRequired`, which is set when a configuration change only takes effect after a restart. The provider icon turns to the warning color when a restart is required or a plugin failed to load, and is neutral while plugins are loading. Its operations are:

- `Add Plugin` adds a package name and version to `Plugins`, loads the package right away and saves the provider's file. For a plugin that failed to load, it replaces the entry, for example to correct a mistyped version. It is refused while the feeds cannot be used.
- `Retry Failed Plugins` tries again to load every plugin that failed, for example after a feed was unreachable.
- `Clear Cache` asks for the unpacked packages in the cache folder to be deleted at the next start, so a rebuilt package with an unchanged version is unpacked again (see [Installing and Updating a Plugin](#installing-and-updating-a-plugin)).

**Plugin** represents one configured package. It has `[State]` properties (`Name`, `Version`, `Description`, `Authors`, `IconUrl`, `Tags`, `Assemblies`, `HostDependencies`, `PrivateDependencies`, `Status`, `StatusMessage`, `IsRestartRequired`), `[Derived]` properties (`Title`, `IconName`, `IconColor`), and a `Remove Plugin` operation that removes the package from the provider's configuration and saves the provider's file. A package that is being loaded has the status Starting. One that failed to load has the status Error, the requested version and the reason in `StatusMessage`. One that was removed or got another version after it was loaded stays in the list in the warning color until the restart.

The DTOs `PluginEntry` and `PluginFeedEntry` live in the `HomeBlaze.Plugins.Models` namespace.

### Changing Plugins

A provider creates its loader from its configuration when it first tries to load a package. Once a plugin has loaded, the provider keeps the loader until the process exits, because unloading assemblies that live subjects still use is not safe. Until then, a configuration change replaces the loader. This decides which changes apply right away:

| Change | Takes effect |
|--------|--------------|
| Add a plugin | Immediately. The package is loaded and its types become available. After a change of `feeds` that waits for a restart, the new plugin waits as well: it fails with that reason instead of being requested from the old feeds, and loads after the restart. |
| Remove a plugin, or change its version | After a restart. The plugin shows a message and `IsRestartRequired` is set. |
| Remove or change a plugin that failed to load | Immediately, because none of its types were registered. |
| Change `feeds`, `hostPackages`, `hostIdentifier` or `cacheDirectory` while no plugin has loaded | Immediately. Plugins that failed to load are loaded again with the new settings. |
| Change `feeds`, `hostPackages`, `hostIdentifier` or `cacheDirectory` after a plugin has loaded | After a restart. `IsRestartRequired` is set, and the loaded plugins keep running. |
| Delete the provider's file | After a restart. The loaded plugins stay in use until then. |

The same rules apply whether the change is made through the operations or by editing the provider's JSON file on disk. The edit dialog of a provider cannot change the lists (`feeds`, `hostPackages` and `plugins`), so edit the file for these.

A corrected feed does not replace packages that were already downloaded, because the cache finds a package by its name and version only. When a wrong feed may have delivered a package, run `Clear Cache` and restart. For the same reason, give providers whose feeds you trust differently a `cacheDirectory` of their own: with a shared cache, the first download decides for all of them.

`Add Plugin` and `Remove Plugin` save the provider's file; a provider that no storage holds logs a warning that the change is lost on restart. Edits on disk are picked up by the storage and applied in the background, so a slow package download does not hold up other file changes. Reverting a pending change clears the restart message again.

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

This model ensures that when a plugin implements a host-defined interface (e.g., `ITemperatureSensor`), the type identity is shared. Plugin-private dependencies are fully isolated, so different plugins can use different versions of the same library without conflict.

### Reference Verification

`NuGetPluginProvider` turns on the loader's `VerifyReferences` option. HomeBlaze's assemblies all carry version 1.0.0 across releases, so the runtime binds a plugin built against any HomeBlaze release, earlier or later, to the running one, and a plugin that uses a member HomeBlaze no longer has would otherwise load and fail only when that code first runs. With the check on, such a plugin fails while loading, is not loaded, and its reason lists the references that do not resolve. See [Reference Verification](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.NuGet.Plugins/README.md#reference-verification) in the loader's README for what is checked and its limits.

### Bootstrap Sequence

Plugins load after the subject tree is up. Files whose type comes from a plugin start as placeholders and are upgraded in place once a provider has added the type.

```mermaid
sequenceDiagram
    participant RM as RootManager
    participant ST as Storage
    participant PP as NuGetPluginProvider
    participant TP as TypeProvider
    participant SG as StartupGate
    participant OS as OpcUaServer

    RM->>RM: Load Root.json
    RM->>ST: Start storage
    ST->>ST: First pass<br/>(unresolvable $type becomes UnknownSubject)
    Note over PP: Providers found in the tree start<br/>like any hosted subject
    PP->>PP: Resolve, classify, validate, download, load
    PP->>TP: AddAssemblies(plugin assemblies)
    TP-->>ST: TypesChanged
    Note over TP: Type registries, components and<br/>the serializer refresh on next use
    ST->>ST: Pass for added types: replace UnknownSubjects<br/>whose type now resolves at the same path
    Note over ST: Upgraded subjects attach and start
    Note over SG: Completes once the root is loaded and every<br/>start, pass, load and upgrade above released its deferral
    SG-->>OS: Completed
    OS->>OS: Build the address space and start
```

The key steps:
1. **Load the tree**: `RootManager` loads `Root.json` and each storage loads its files in its first pass. A JSON file whose `$type` cannot be created yet becomes an [`UnknownSubject`](storage.md#unknown-types).
2. **Load plugins**: every `NuGetPluginProvider` in the tree starts, loads its packages and adds their assemblies to `TypeProvider` with `AddAssemblies`.
3. **Refresh**: `TypeProvider` raises `TypesChanged`. `SubjectTypeRegistry`, `SubjectComponentRegistry` and `ConfigurableSubjectSerializer` rebuild their caches when they next see a new type list, and every storage runs a pass that replaces its `UnknownSubject`s whose type now resolves. The pass also parses a markdown page again when one of its blocks had a type that now resolves, which replaces the error box of the block with its widget.
4. **Settle**: whatever is still unknown after all providers have finished stays an `UnknownSubject` with its reason.
5. **Startup completes**: the `StartupGate` on the subject context completes once the root is loaded, the queued hosted subject starts ran, the storages finished their first pass, every provider finished its initial load and the placeholder upgrades this triggered are done. Each of these defers the gate through `IStartupCompletion` until its work ran. The OPC UA server waits for it, so subjects of plugin types are in its address space, see [OPC UA](../../administration/opc-ua.md) and [Known Limitations](#known-limitations).

`HomeBlaze.Plugins` itself is registered with `TypeProvider` at startup so that `NuGetPluginProvider` files resolve during the first pass.

### Multiple Providers

Each `NuGetPluginProvider` has its own loader and its own `LoadedPlugins`, so several providers can coexist, for example one per feed or per team. They share the process, which has consequences:

- **Shared packages load once per process.** A host-shared package (see [Host-Shared Package Discovery](#host-shared-package-discovery)), which can hold contracts, subjects and UI, is loaded once into the default `AssemblyLoadContext`, and the first loaded version wins for all providers. Configure plugins that share a package in one provider so they load together and the loader picks one version that satisfies all of them. A plugin added later, with `Add Plugin` or in another provider, uses the loaded version and fails when its version range excludes it.
- **Every plugin declares the packages it shares.** A declaration in `plugin.json` counts only for the plugins that load together with the one that has it. A plugin added later, with `Add Plugin` or in another provider, that uses the package without declaring it gets a copy of its own, whose types are skipped: until a restart when both are in one provider, and for good when they are in two. So declare a shared package in every plugin that uses it, or put the attribute into the package itself or its name into `hostPackages`, which hold for every plugin, see [Host-Shared Package Discovery](#host-shared-package-discovery).
- **Duplicate type names are skipped.** When a provider adds a type whose full name is already registered from another assembly, the type is skipped (a type of a shared package that another provider registered already is the same type, not a duplicate) and a warning names both assemblies. The plugin's `StatusMessage` counts the skipped types, names the first five and says what to do. There are three causes: plugins that have their own copies of a package (see above), a plugin that is configured twice, such as in two providers, and a provider that was created again because its file was renamed or its storage connected again. The first two need a change of the configuration, the last one only a restart.
- **The cache can be shared.** Packages are extracted into a temporary folder and moved into place, so providers that use the same `cacheDirectory` do not corrupt each other's extractions. The first of them to load runs a requested `Clear Cache` for both. When the cache folder of a provider lies inside or around the cache folder another provider has already used, its `Clear Cache` is skipped with a warning and stays requested, because the other provider may have packages in use there. Which of the two providers clears its folder therefore depends on the load order; either outcome is safe.

### Writing a Provider

`NuGetPluginProvider` is one way to add types. Any subject can be a plugin provider: get `TypeProvider` injected and call `AddAssemblies` with the assemblies to register. A provider that lives in a JSON file like `NuGetPluginProvider` must implement `IConfigurable`, because storages only create `IConfigurable` types from JSON files; a file of any other type stays an `UnknownSubject` (see [Configurable Subjects](../../development/configurable-subject.md)).

```csharp
[InterceptorSubject]
public partial class MyPluginProvider : BackgroundService, IConfigurable
{
    private readonly TypeProvider _typeProvider;

    public MyPluginProvider(TypeProvider typeProvider)
    {
        _typeProvider = typeProvider;
        PluginFolder = "MyPlugins";
    }

    [Configuration]
    public partial string PluginFolder { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var assemblies = LoadMyAssemblies(PluginFolder);
        var skippedTypes = _typeProvider.AddAssemblies(assemblies);
        // Log skippedTypes: their full names are already registered from other assemblies.
        return Task.CompletedTask;
    }
}
```

`AddAssemblies` raises `TypesChanged` once when at least one type was added, and storages then upgrade their `UnknownSubject`s automatically. Handlers of `TypesChanged` run synchronously on the calling thread. Removing assemblies is not supported: added types stay registered until the process exits.

### Sample Plugins

The sample plugins demonstrate the recommended headless/UI separation pattern and the host-shared package discovery mechanism:

- **`MyCompany.Abstractions`**: a shared contract package defining the `IMyDevice` interface. Declares itself as host-shared via `[assembly: AssemblyMetadata("Namotion.NuGet.Plugins.HostPackage", "HomeBlaze")]`, so the loader automatically loads it into the default `AssemblyLoadContext` without any manual `HostPackages` configuration.
- **`MyCompany.SamplePlugin1`**: a headless library containing a temperature sensor device subject that generates fake sensor data using the Bogus library. Implements `IMyDevice` from `MyCompany.Abstractions`. This package has no Blazor or UI dependencies.
- **`MyCompany.SamplePlugin1.HomeBlaze`**: a Razor SDK project containing Blazor UI components (widget and edit components) for the sample temperature sensor. It references `MyCompany.SamplePlugin1` as a dependency and includes a `plugin.json` declaring `hostDependencies`.
- **`MyCompany.SamplePlugin2`**: a second headless library containing a light sensor device subject. Also implements `IMyDevice`.
- **`MyCompany.SamplePlugin2.HomeBlaze`**: a Razor SDK project containing Blazor UI components for the light sensor. Follows the same pattern as plugin 1.

All projects produce `.nupkg` files on build via `GeneratePackageOnBuild`. Listing `MyCompany.SamplePlugin1.HomeBlaze` in `Plugins.json` transitively pulls in `MyCompany.SamplePlugin1` and `MyCompany.Abstractions`. The development `Data/Files/Plugins.json` loads both sample plugins from the local folder feed described in [Configuration](#configuration). Because both plugins share `MyCompany.Abstractions` in the default context, type identity is preserved: `IMyDevice` is the same type across all plugins.

### Static Files

A plugin's styles and scripts are served from its loaded package at `_content/{package}/{path}`, the URL the same files have when the Razor class library is referenced at build time. A component therefore works unchanged in both loading modes, for example a JavaScript module imported with `import("./_content/MyCompany.SamplePlugin1.HomeBlaze/SampleDevice1Widget.razor.js")`.

- **What is served**: only the files in the `staticwebassets` folder of the plugin package itself and of the packages it shares with other plugins (see [Host-Shared Package Discovery](#host-shared-package-discovery)). `NuGetPluginProvider` adds every plugin it loaded to `PluginStaticAssets` before it adds the plugin's types. They stay served until the process exits, because a loaded plugin is never unloaded. Files of its isolated dependencies are not served, and a warning is logged when such a dependency has any. A path that is rooted, holds a backslash, has a segment starting with a dot or leaves the folder is answered with 404.
- **One version per package**: every plugin that uses a package holds a registration of it, also from another provider's cache folder, and its files are served from the folder of a live registration until the last one is removed. Another version under the same name is not served until a restart: the plugin's status message says why, and its other packages, its own included, are still served. The registrations of a removed or re-created provider stay until restart, so the files of the old copy keep being served.
- **Access**: unlike the static files of the host, the files need a signed-in person, or `anonymous` with roles, as the pages that use them do. `PluginStyleSheets` renders inside the account gate and not on static pages, so neither the sign-in dialog nor the error page names the installed plugins.
- **Host files win**: `MapStaticAssets` maps the files of the host with literal routes, which take precedence over the plugin route `_content/{package}/{**path}`, so a plugin cannot replace a file of the host.
- **Scoped styles**: the page head links the scoped style bundle (`*.bundle.scp.css`) of every loaded plugin package, after the style sheets of the host. `PluginStyleSheets` renders the links through `HeadContent` and follows `PluginStaticAssets`, so an open page gets the link of a plugin that loads later, for example through `Add Plugin`, without a reload. A page or component that renders its own `HeadContent` hides the links while it is shown, because the head shows only the most recently rendered one. Its scripts load on first use.
- **Caching**: the files are not fingerprinted. They are served with `Cache-Control: no-cache`, a weak ETag and `Last-Modified`, so the browser revalidates them and gets the current files on the next page load. Every response has `X-Content-Type-Options: nosniff`.

The Razor SDK packs the files of `wwwroot`, the scoped style bundle and the `.razor.js` modules into the `staticwebassets` folder of the package, taking them from the static web assets manifest that the build writes. `dotnet pack --no-build` reads the manifest of the configuration it packs, which is Release by default, while a plain `dotnet build` writes only the Debug one, so it fails or packs the files of an older Release build. Let `dotnet pack` build, or pass the same `-c` to both commands, for a project of this repository also `-p:IsPackable=true`. A project with `GeneratePackageOnBuild`, such as the sample plugins, packs through `dotnet build` instead, because its `dotnet pack` does not build.

### Installing and Updating a Plugin

A container keeps the data folder on its `/data` volume across restarts. This provider loads plugins from the local feed folder `Plugins` in the data folder, `/data/Plugins` in a container, and from nuget.org for dependencies that are not in that folder:

```json
{
  "$type": "HomeBlaze.Plugins.NuGetPluginProvider",
  "feeds": [
    { "name": "local", "url": "Plugins" },
    { "name": "nuget.org", "url": "https://api.nuget.org/v3/index.json" }
  ],
  "hostIdentifier": "HomeBlaze",
  "hostPackages": [],
  "plugins": [
    { "packageName": "MyCompany.SamplePlugin1.HomeBlaze", "version": "1.0.0" }
  ]
}
```

The default cache folder `Plugins/Cache` lies inside this feed folder. Use a cache folder that holds only the plugin cache. `Clear Cache` deletes only the unpacked packages in it, the `{id}/{version}` folders that hold a `.nuspec`, and keeps anything else. The cache folder must not be a filesystem root, a feed folder or a folder that contains one, and the provider's plugins fail to load otherwise; a folder inside or beside a feed, such as the default, is fine.

To pack a plugin, run `dotnet pack -c Release -p:IsPackable=true -p:LibraryPackageVersion=<release>` and let it build. `<release>` is the version of the HomeBlaze release that the installation runs, or for an edge build the latest release when it was built, for example `0.11.0`. The package then requires the `Namotion.Interceptor` libraries in this version; without it the package requires 1.0.0, which a published HomeBlaze image refuses. Set the version of the plugin itself in its project files, because one on the command line would also apply to the HomeBlaze packages it depends on. See [Static Files](#static-files) before you use `--no-build` or `GeneratePackageOnBuild`. Copy the resulting `.nupkg` into the feed folder, `data/Plugins` next to the compose file and `/data/Plugins` in the container, together with your own packages it depends on that no remote feed serves, such as `MyCompany.SamplePlugin1` and `MyCompany.Abstractions` for the sample.

The private packages of a plugin, the ones it loads into its own context, must be in a feed: your own packages in the feed folder and public ones such as `Bogus`, which the sample needs, from nuget.org. So must shared contract packages that HomeBlaze does not contain, such as `MyCompany.Abstractions`, also when a `hostPackages` pattern matches them. Packages of the .NET shared framework, such as `Microsoft.Extensions.Hosting.Abstractions` or `Microsoft.AspNetCore.Components.Web`, and packages of HomeBlaze, such as `HomeBlaze.Abstractions` or `MudBlazor`, come from the running application and need not be in a feed. A plugin built against an older version of a framework package loads; one that requires a newer major or minor version than the running framework provides fails with a reason that names both versions.

To install a new plugin, as a full administrator, copy its package into `data/Plugins` and run `Add Plugin` on the provider. It loads right away, without a restart (see [Changing Plugins](#changing-plugins)).

To update a loaded plugin, as a full administrator:

1. Copy the new package into `data/Plugins`. When its version changed, set the new version in `plugins` of the provider's file on disk, such as `data/Files/Plugins.json`.
2. When the package was rebuilt with the same version, run `Clear Cache` on the provider, which deletes the unpacked packages at the next start. The cache keeps one folder per package version, so a rebuilt package with an unchanged version is ignored until the cache is cleared. A new version gets its own folder, so it needs no `Clear Cache`; clearing the cache then only frees the space the old versions take.
3. Run `Shut down` on the Installation subject, or restart the application another way.

The clear runs before the provider loads its first plugin, normally at startup, and at most once per process for each cache folder, so it never deletes packages in use: the loaded assemblies and the served static files live in the cache folder. For providers that share a cache folder, see [Multiple Providers](#multiple-providers).

`Shut down` is only available in a container; see [Restart policy and plugins](../../administration/installation.md#restart-policy-and-plugins) for the restart policy it needs.

### Host-Shared Package Discovery

Plugin dependencies that need to be shared across plugins (e.g., contract/abstractions packages) must be loaded into the default `AssemblyLoadContext` to preserve type identity. The loader discovers host-shared packages through three complementary mechanisms:

1. **Assembly attribute**: the contract package author adds `[assembly: AssemblyMetadata("Namotion.NuGet.Plugins.HostPackage", "HomeBlaze")]`. The value is a host identifier; the loader only recognizes this attribute when `HostIdentifier` is configured in the options and the attribute value matches (case-insensitive). The loader detects this via `System.Reflection.Metadata` without loading the assembly into any context.
2. **`plugin.json` manifest**: the plugin author includes a `plugin.json` file in the nupkg root with a `hostDependencies` array listing packages that should be host-shared. This is useful when the contract author has not added the attribute.
3. **`HostPackages` configuration**: the host author lists glob patterns in the loader options as a manual fallback.

These three sources are additive: a package is host-shared if any source declares it so.

A shared package is not limited to contracts: it may contain subject types, UI components and their static files that several plugins use. The provider registers the types of `NuGetPlugin.SharedAssemblies` with the plugin's own, so a subject of a shared type is created from its JSON file and its components are found. The plugin page lists these assemblies marked `(shared)`. The [reference verification](#reference-verification) checks a plugin and the builds of its shared assemblies that it will bind to, without loading them into the default context, so a plugin that fails it, also because of a broken type in a shared package, pins no version.
See the [Namotion.NuGet.Plugins README](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.NuGet.Plugins/README.md) for full details on each mechanism.

> **Note:** UI libraries like MudBlazor are automatically detected as host dependencies when the host application references them (they appear in the host's `deps.json`). Such packages are skipped during resolution, and a plugin that requires a newer major or minor version than the host has (e.g., MudBlazor 9.2 when the host uses 9.0) fails at load time with a reason that names both versions. A plugin built against an older major (e.g., MudBlazor 8 when the host uses 9) passes this check and fails the [reference verification](#reference-verification) when it uses an API the host's version lacks.

## Key Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Plugin contract | Subject types only | Everything is a subject, so there are no separate plugin interfaces |
| Distribution | NuGet packages | Standard .NET ecosystem, versioning, feeds |
| Loading modes | Build-time + runtime | Core compiled in, extensibility via dynamic loading |
| Bootstrap | Provider subjects in the tree, placeholders for unknown types | Plugins load like any other subject; files whose type arrives later upgrade in place |
| Configuration | `NuGetPluginProvider` JSON files anywhere in the tree | Plugin configuration is ordinary subject configuration; several providers can coexist |
| Provider contract | `TypeProvider.AddAssemblies` and `TypesChanged` | No new interface or host service; any subject can contribute types |
| Assembly isolation | Per-plugin-group `AssemblyLoadContext` | Isolates plugins while sharing host types via default context |
| Dependency resolution | Eager transitive with validation | Full dependency tree resolved before loading, semver validated |
| Version conflicts | Fail-fast for host conflicts | Inconsistent default context is unsafe; plugin failures are isolated |
| Runtime loader | `Namotion.NuGet.Plugins` (standalone) | General-purpose, no HomeBlaze dependency |
| Plugin updates | Adding is immediate; removing and updating need a restart | Loaded assemblies cannot be unloaded safely while subjects use them |
| Host-shared discovery | Automatic via attribute + plugin.json + manual config | Three complementary actors (contract author, plugin author, host author) can declare packages as host-shared; manual config becomes a fallback, not the primary mechanism |

## Known Limitations

- **Starting needs the feeds.** The versions of a plugin and its dependencies are resolved from the feeds at every start, also when all packages are in the cache. When a feed cannot be reached, such as when the server is up before the router after a power cut, the plugins that need it fail until `Retry Failed Plugins` or a restart.
- **Removing a provider keeps its types.** Deleting a provider file leaves the types it added registered until the next restart.
- **Subjects attached at runtime are missing from OPC UA until the server restarts.** The OPC UA server builds its address space once when it starts. It removes the nodes of a detached subject and adds none for an attached one. Subjects whose type comes from a plugin added while running, subjects upgraded from placeholders because of it, and subjects recreated at runtime (for example when a storage connects again) are missing from OPC UA until the server is restarted with its Stop and Start operations or the application restarts.
- **A slow startup leaves plugin subjects out of OPC UA.** The OPC UA server waits at most five minutes for startup to complete, for example for a plugin download from a slow feed. After that it starts with the subjects present at that point and logs a warning; stopping and starting the server rebuilds its address space.
- **Connecting a storage again loads packages again.** The passes of a storage keep its unchanged subjects, including any `NuGetPluginProvider` in it (see [Following Changes in the Storage](storage.md#following-changes-in-the-storage)). Applying the configuration of the storage with a changed connection setting, such as its storage type or connection string, or while its status is not `Connected`, connects again and creates all its subjects again instead, and a provider created again loads its packages again into new load contexts. The types registered by the earlier copy are kept and the new copies are skipped as duplicates, and the memory of the earlier copies is only released on restart.
- **A provider created again does not know what the earlier copy loaded.** A provider that a storage creates again, because it connects again or the provider's file was renamed or restored, starts without the state of the old one. It does not set `IsRestartRequired` for a removal or version change that the old one was waiting on, and after a version change it shows the new version as running while the types of the version loaded first stay registered until a restart.

## Planned

### Runtime Plugin Unload/Reload

Currently removing or updating a plugin, or a package plugins share, requires an application restart. Runtime unloading is planned in [issue #1207](https://github.com/RicoSuter/Namotion.Interceptor/issues/1207) but involves several challenges beyond assembly unloading:

1. **Assembly unloading**: `NuGetPluginLoader.UnloadPlugin()` already supports unloading the plugin's `AssemblyLoadContext`. However, host-shared assemblies loaded into the default context cannot be unloaded.
2. **Subject instance lifecycle**: When a plugin is unloaded, subject instances created from plugin types are still live in the object graph. These must either be removed from the graph entirely, or converted to placeholders that preserve their state without requiring the original type, as [`UnknownSubject`](storage.md#unknown-types) already does for files whose type is not loaded.
3. **Reload sequence**: After unloading, the updated plugin version must be downloaded, loaded into a fresh `AssemblyLoadContext`, and subject instances re-created from the preserved state.
4. **UI invalidation**: Blazor components from the old plugin must be replaced or removed when the plugin is unloaded.
5. **Shared packages**: Packages that plugins share are loaded into the default context, which never unloads, so their version is fixed until restart. Unloading them needs a collectible load context per shared package and version, from which the plugin contexts resolve the shared assemblies, released with the last plugin that uses it; the shared package registry then releases the version, and the types of the package leave the `TypeProvider` and its caches. Their static files are already registered with removable handles, counted per plugin.
6. **Navigation menu**: The shared navigation menu (`NavigationTreeService`) reads whether a type is browsable or has a page component only when it walks the graph after a structure change. Loading a plugin upgrades its placeholders, which is such a change, but unloading a plugin changes the types without one. Unloading must therefore mark the menu stale and drop the kept navigation structure, not only schedule a build, or pages of the plugin's types linger in the sidebar and the top bar. See [Navigation](navigation.md#kept-structure).
