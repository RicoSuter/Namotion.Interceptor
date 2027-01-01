---
title: Paths and Services
navTitle: Paths and Services
---

# Paths and Services

How a subject runs, which services it takes and how it reaches other subjects. Part of [Building Custom Subjects](../building-subjects.md).

## Configuration Lifecycle

A subject that is stored in a configuration file implements `IConfigurable`. Without it, the subject cannot be loaded or saved, and the create dialog does not offer it. `ApplyConfigurationAsync` is the place to react when the configuration changes, and does nothing otherwise:

```csharp
public partial class Motor : IConfigurable
{
    [Configuration]
    public partial string ConnectionString { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken ct = default)
    {
        // Called after [Configuration] properties are updated
        // Use this to:
        // - Reconnect to external systems
        // - Recalculate cached values
        // - Validate and fix invalid combinations
        return Task.CompletedTask;
    }
}
```

When a running instance cannot take over a new value, HomeBlaze creates a new instance instead, see [Updating in place or recreating](../configurable-subject.md#updating-in-place-or-recreating).

## Saving Configuration from Code

A value that the subject learns itself and that must survive a restart, such as a renewed token, is a `[Configuration]` property too. After changing it, write the configuration with the nearest `IConfigurationWriter` above the subject, which is in `HomeBlaze.Storage.Abstractions`:

```csharp
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor.Tracking.Parent;

private async Task SaveConfigurationAsync(CancellationToken cancellationToken)
{
    var writer = this.TryGetFirstParent<IConfigurationWriter>();
    if (writer is null || !await writer.WriteConfigurationAsync(this, cancellationToken))
    {
        _logger.LogWarning("The configuration was not saved and is lost on restart.");
    }
}
```

There is no writer when the subject runs in a plain .NET host, and the result is false when no stored configuration contains the subject.

## Background Services

Extend `BackgroundService` for subjects that need to run continuously:

```csharp
[InterceptorSubject]
public partial class Motor : BackgroundService
{
    [State]
    public partial MotorStatus Status { get; set; }

    [State]
    public partial int CurrentSpeed { get; set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Status = MotorStatus.Starting;
        await Task.Delay(500, stoppingToken);
        Status = MotorStatus.Running;

        while (!stoppingToken.IsCancellationRequested)
        {
            // Update state
            CurrentSpeed = await ReadSpeedFromHardware();

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }

        Status = MotorStatus.Stopped;
    }
}
```

**The host automatically:**
- Starts `BackgroundService` subjects when loaded
- Stops them gracefully on shutdown
- Handles cancellation via `stoppingToken`

## Constructor Injection

Subjects can inject services via constructor. The system uses `ActivatorUtilities.CreateInstance` to resolve dependencies from the DI container. This also holds for a subject that is nested in the configuration of another subject, for example the child of a grid cell, and for a subject that a block on a markdown page creates.

**Basic pattern:**

```csharp
[InterceptorSubject]
public partial class Widget : IConfigurable
{
    private readonly SubjectPathResolver _pathResolver;
    private readonly ILogger<Widget> _logger;

    [Configuration]
    public partial string Path { get; set; }

    public Widget(SubjectPathResolver pathResolver, ILogger<Widget> logger)
    {
        _pathResolver = pathResolver;
        _logger = logger;
        Path = string.Empty;
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}
```

## Available Injectable Services

| Service | Purpose |
|---------|---------|
| `ISubjectPathResolver` | Resolve subjects, properties and values from paths for a subject that reads for itself, also relative to a page, and get the paths of subjects |
| `SubjectPathResolver` | The same in `HomeBlaze.Services` with the permissions of the viewer, for everything a person is shown, and with `PathsVersion` for a component that keeps what it resolved instead of resolving it in each render. Not for plugins without UI |
| `RootManager` | Access root subject. In `HomeBlaze.Services`, not for device libraries |
| `SubjectTypeRegistry` | Resolve types by name. In `HomeBlaze.Services`, not for device libraries |
| `ConfigurableSubjectSerializer` | Serialize/deserialize subjects. In `HomeBlaze.Services`, not for device libraries |
| `IHttpClientFactory` | HTTP client management |
| `TimeProvider` | The current time and timers, which a test can advance |
| `ILogger<T>` | Logging |
| `IInterceptorSubjectContext` | Interceptor context for property tracking |
| `IEventBus` | Subscribe to the events of all subjects, see [Publishing Events](operations-and-events.md#publishing-events) |

## Data Folder

A library that keeps files of its own, such as a cache of known devices, puts them in a subfolder of the data folder, the folder of the root configuration file. `IDataDirectoryProvider` is not a constructor parameter: get it from the context of the subject. It is missing in a host that provides none, and before the subject has a context.

```csharp
var dataDirectory = ((IInterceptorSubject)this).Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory;
```

## Referencing Other Subjects

Use paths to reference subjects in the object graph. See [Paths](../../administration/paths.md) for full documentation.

**Quick Reference:**

| Prefix | Example |
|--------|---------|
| `/` (absolute) | `/Demo/Conveyor` |
| `./` (relative) | `./Child/Property` |
| `../` (parent) | `../Sibling/Property` |
| Brackets | `/Devices[0]` (for non-inlined collection indices) |

Use `SubjectPathResolver` to resolve a path for a viewer. A subject that takes the path from its configuration calls `ResolveScopedSubject`, passes itself and resolves for each viewer with the permissions of that viewer, which its component has as `Permissions`:

```csharp
public IInterceptorSubject? ResolveSubject(IUserPermissions permissions)
{
    if (string.IsNullOrEmpty(Path))
        return null;

    // Handles /, ./, ../, relative paths and the names of blocks on a markdown page
    return _pathResolver.ResolveScopedSubject(Path, PathStyle.Canonical, this, permissions) is { } subject && permissions.CanRead(subject)
        ? subject
        : null;
}
```

`ResolveScopedSubject` and `ResolveScopedValue` with the permissions of the viewer are extension methods in `HomeBlaze.Services`. When the subject is on a markdown page, a relative path starts at the page and its first segment can be the name of a block on that page, as [Paths](../../administration/paths.md) describes for page authors. When the subject is not on a page, they resolve relative to the subject, like `ResolveSubject` with the subject as the third argument. They return null unless the viewer may read every member the path reads through, and `ResolveScopedValue` also the property it ends at. `ResolveScopedValue` also gives null for a value that only pages can read, such as the `Value` of a [CalculatedValue](../../administration/widgets/calculated-value.md), whose state metadata has `PublishesChanges = false`. A component that shows a value in its render uses `ResolveReadableProperty` instead, which finds it. A resolved subject is checked with `CanRead` before it is shown, as `ValueReader.ResolveSubject` does. Do not keep the result in a `[Derived]` or other public property: it is the same for every viewer, and page expressions and the MCP tools read it, so it would show a subject or value to a viewer who may not read it.

A subject that reads for itself, such as a controller that follows a sensor, has no viewer. It uses the methods of the same names in `HomeBlaze.Abstractions` on `ISubjectPathResolver`, which take no permissions and check none. Never use them for what a component shows.

In a `[Derived]` getter, a resolution depends on what its path passes through: the property is computed again when a subject or property on the path changes, or when a target appears where the path stopped resolving, such as a property added at run time, but not when subjects are attached, moved or detached elsewhere in the graph, unless the search for a path meets a cycle, a subject outside the root or a property that is not intercepted, or an absolute path or a subject's path is resolved while no root is set, where it is computed again on every such change. A resolution in a component's render depends on `PathsVersion` instead, which changes on every such change. So does a `[Derived]` getter while its permissions refuse a member the path reads through, because what ends a refusal, such as other policies, may not be on the path. A refusal of only the property that `ResolveScopedValue` ends at adds no such dependency.

The resolver unescapes each segment of a path, so a path from a URL must still be escaped. A page component gets it with `UrlPaths.GetEscapedPathBelow`. An endpoint with a `{**path}` parameter passes the route value, which ASP.NET Core has already unescaped, through `UrlPaths.EscapeRouteValue`. Without it, a key such as `100%25` is not found. Both are in `HomeBlaze.Services`.

## Path Properties

`[SubjectPath]` on a `string` `[Configuration]` property makes the generated properties editor show a [`SubjectPathField`](#subjectpathfield-component), so that the path can be picked as well as typed. Without a type the path leads to a property, and with a type to a subject of that type, which can be an interface:

```csharp
[Configuration]
[SubjectPath]
public partial string? Path { get; set; }

[Configuration]
[SubjectPath(typeof(ValueMap))]
public partial string? Map { get; set; }
```

A subject that can deliver a picture implements `IImageProvider`, and a subject that needs one declares a `[Configuration]` `string` property with `[SubjectPath(typeof(IImageProvider))]`. One with live video also implements `IVideoStreamProvider`, which hands out the H.264 frames as they come from the source, and a [CameraTile](../../administration/widgets/camera-tile.md#live-video) then plays them.

Without a type, `Kind` says what the path leads to, with the flags of `SubjectPathKind` that combine with OR: `Property`, the default, for a property that holds a value, `Attribute` for an attribute of a property or of an operation, such as `Minimum`, and `Operation` for an `[Operation]` or `[Query]` method. The picker lists an attribute below its property and never offers the metadata of `KnownAttributes.State` and `KnownAttributes.Configuration`. An attribute is a property of the subject, so its path is the name under which the subject registers it, for example `/Demo/Conveyor/TargetSpeed_Minimum`, or `Speed@Minimum` for an attribute added at runtime.

`ValueTypes` names the types that the value of a property or an attribute may have, and null, the default, accepts any type. A nullable type counts as its underlying type. A type matches when it is assignable to one of them or, for an open generic type, when it implements or derives from a closed form of it. `typeof(Enum)` matches only enum types, not a property declared as `System.Enum`. `typeof(INumber<>)` matches the numbers that the number widgets read: the built-in integral types, `float`, `double` and `decimal`, so neither `char` nor types such as `Half` or `Int128`. `ValueTypes` does not restrict an operation. `IsWritable = true` keeps only properties and attributes with a public setter and never matches an operation. `Kind`, `ValueTypes` and `IsWritable` are ignored for a path to a subject, so do not set them together with a type:

```csharp
[Configuration]
[SubjectPath(ValueTypes = [typeof(INumber<>)], IsWritable = true)]
public partial string? Path { get; set; }

[Configuration]
[SubjectPath(Kind = SubjectPathKind.Operation)]
public partial string? Operation { get; set; }

[Configuration]
[SubjectPath(Kind = SubjectPathKind.Property | SubjectPathKind.Operation, ValueTypes = [typeof(bool), typeof(Enum)])]
public partial string? Target { get; set; }
```

The attribute only changes the editor: the subject still resolves the path itself. The picker returns absolute paths, so a relative path has to be typed.

On a `[State]` property with a type, the property panel shows the subject at the path with a button that opens it. Use it to point at a subject elsewhere in the tree without attaching it, see [Shared Child Subjects](modeling.md#shared-child-subjects):

```csharp
[State("Device")]
[SubjectPath(typeof(IInterceptorSubject))]
public partial string? DevicePath { get; internal set; }
```

## SubjectPathField Component

In an Edit component of a project that references `HomeBlaze.Components`, use the `SubjectPathField` component for a path. A device library does not reference that project and gets the same field through [`[SubjectPath]`](#path-properties) and the generated properties editor. The component provides a text input with a browse button that opens a tree picker dialog:

```razor
@using HomeBlaze.Components.Inputs

<SubjectPathField @bind-Value="_path"
                  @bind-Value:after="OnFieldChanged"
                  Label="Subject Path"
                  Placeholder="e.g., / or /Demo/Conveyor"
                  Class="mt-4" />
```

**Features:**
- Text input for direct path entry
- Search icon button opens tree picker dialog
- Tree shows all subjects with lazy loading
- State properties and child properties are displayed, and operations when `CanSelectProperty` accepts them
- Disabled properties shown grayed but still selectable
- Preview shows resolved value

**Parameters:**

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `Value` | `string?` | `null` | The path value (two-way bindable) |
| `Label` | `string` | `"Path"` | Input label |
| `Placeholder` | `string` | `"Enter path or click to browse"` | Placeholder text |
| `Variant` | `Variant` | `Variant.Text` | MudBlazor input variant |
| `Required` | `bool` | `false` | Whether a `MudForm` reports the empty field as invalid |
| `ErrorText` | `string?` | `null` | The message to show on the field as an error |
| `LocalSubjects` | `IDictionary<string, IInterceptorSubject>?` | `null` | The blocks of the page that the path is for. When set, also when empty, the picker offers values that only a page can read |
| `Class` | `string?` | `null` | CSS class for styling |
| `IsPropertyVisible` | `Func<RegisteredSubjectProperty, bool>?` | `null` | Which properties the picker shows |
| `CanSelectProperty` | `Func<RegisteredSubjectProperty, bool>?` | `null` | Which properties can be picked. An operation is listed only when this accepts it. Typed text is not checked |
| `CanSelectSubject` | `Func<IInterceptorSubject, bool>?` | `null` | Which subjects can be picked. Typed text is not checked |
