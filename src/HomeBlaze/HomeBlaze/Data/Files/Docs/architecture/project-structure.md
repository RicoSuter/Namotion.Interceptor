---
title: Project Structure
navTitle: Project Structure
---

# Project Structure

This document describes the modular architecture for HomeBlaze v2.

## Design Goals

1. **Modularity**: Each project can be used independently
2. **Pure Domain Layer**: Backend services have no UI dependencies
3. **Blazor Separation**: UI components isolated in dedicated projects
4. **Library Reuse**: Build custom apps using HomeBlaze as a library
5. **Clean Layering**: No upward dependencies, abstractions split by concern

## Dependency Graph

Arrows point from user to used (consumer -> dependency):

```
                    HomeBlaze
                        |
                        v
                  HomeBlaze.Host
                        |
          +-------------+-------------+
          |                           |
          v                           v
  HomeBlaze.Storage.Components  HomeBlaze.Host.Services
          |                           |
          +-----------+---------------+
                      |
                      v
              HomeBlaze.Storage
                      |
                      v
              HomeBlaze.Services
                  (+ SubjectComponentRegistry)
                      |
    +-----------------+------------------+
    |                 |                  |
    v                 v                  v
HomeBlaze.     HomeBlaze.        HomeBlaze.
Storage.Abs.   Components.Abs.   Abstractions
    |                 |                  |
    +-----------------+------------------+
                      |
                      v
             Namotion.Interceptor.*
```

`HomeBlaze.Components.Abstractions` uses `HomeBlaze.Authorization.Abstractions` for `PermissionsComponentBase`, and `HomeBlaze.Authorization.Abstractions` uses `HomeBlaze.Abstractions`. `HomeBlaze.Authorization.Abstractions` never references `HomeBlaze.Components.Abstractions`.

## Naming

The end of a name says what a project holds and who may reference it.

| Name | Holds | Referenced by |
|------|-------|---------------|
| `HomeBlaze.<Area>` | Subjects, services and logic, no UI | HomeBlaze only |
| `HomeBlaze.<Area>.Abstractions` | Interfaces, attributes and small helpers | HomeBlaze and plugins |
| `HomeBlaze.<Area>.Components` | The UI of the area | HomeBlaze only |
| `HomeBlaze.<Area>.Components.Shared` | UI of the area that others reuse | HomeBlaze and plugins |
| `Namotion.Devices.<Name>` | The subjects of a device or protocol, no UI | Any .NET application |
| `Namotion.Devices.<Name>.HomeBlaze` | The UI of these subjects in HomeBlaze | HomeBlaze |
| `Namotion.Services.<Name>`, `Namotion.Services.<Name>.HomeBlaze` | The same for an online service, such as Pushover | As for a device |

The `<Area>` is left out for what belongs to no area, such as `HomeBlaze.Abstractions` and `HomeBlaze.Components`. `HomeBlaze.Host`, the application host, and `HomeBlaze.Samples` hold UI too.

A device library works without HomeBlaze: it references only the abstractions projects it needs, and everything that needs HomeBlaze itself is in its `.HomeBlaze` project, which references `HomeBlaze.Components.Abstractions` and the shared component libraries it uses. A plugin follows the same two rules, whatever its name.

Where code goes:

- An area with its own UI or real helper code gets its own `HomeBlaze.<Area>.Abstractions`, such as History and Cameras. Plain device interfaces share one package.
- UI that works with any subject of a kind through an interface is UI of HomeBlaze, not of a device library. A small single widget goes into `HomeBlaze.Components`, such as `DoorLock`. A larger area gets its own `HomeBlaze.<Area>.Components`, such as History with `HistoryChart` and Cameras with `CameraTile`.
- A device library registers no services of the host and maps no endpoints, because a plugin is loaded after the start. What needs that belongs to an area of HomeBlaze. Its `Add...` extension for a plain .NET host without HomeBlaze is something else and stays.

What plugins may rely on is described in [Versioning and Compatibility](design/versioning.md#abstractions-layering-implemented).

## Project Overview

| Project | SDK | Purpose |
|---------|-----|---------|
| `HomeBlaze.Abstractions` | Microsoft.NET.Sdk | Core metadata interfaces (IIconProvider, ITitleProvider) |
| `HomeBlaze.Storage.Abstractions` | Microsoft.NET.Sdk | Storage contracts and configuration attributes |
| `HomeBlaze.Components.Abstractions` | Microsoft.NET.Sdk | UI component abstractions and attributes |
| `HomeBlaze.Authorization.Abstractions` | Microsoft.NET.Sdk | What the viewer may see and do, and the operation gate |
| `HomeBlaze.Cameras.Abstractions` | Microsoft.NET.Sdk | Camera contracts |
| `HomeBlaze.Services` | Microsoft.NET.Sdk | Backend domain services (no UI) |
| `HomeBlaze.Host.Services` | Microsoft.NET.Sdk | UI-agnostic services (no MudBlazor) |
| `HomeBlaze.Storage` | Microsoft.NET.Sdk | File storage domain logic (no UI) |
| `HomeBlaze.Components` | Microsoft.NET.Sdk.Razor | UI components that the projects of HomeBlaze share |
| `HomeBlaze.History.Components.Shared` | Microsoft.NET.Sdk.Razor | The history chart, also for plugins |
| `HomeBlaze.Cameras.Components` | Microsoft.NET.Sdk.Razor | The UI of any camera, such as the tile and the full screen view |
| `HomeBlaze.Storage.Components` | Microsoft.NET.Sdk.Razor | Storage UI (Monaco editor, icons) |
| `HomeBlaze.Host` | Microsoft.NET.Sdk.Razor | Blazor application host (MudBlazor) |
| `HomeBlaze.Plugins` | Microsoft.NET.Sdk | Runtime NuGet plugin loading integration |
| `HomeBlaze` | Microsoft.NET.Sdk.Web | Minimal host (Program.cs only) |

## Test Projects

| Project | Tests For |
|---------|-----------|
| `HomeBlaze.Services.Tests` | HomeBlaze.Services (+ SubjectComponentRegistry) |
| `HomeBlaze.Host.Services.Tests` | HomeBlaze.Host.Services |
| `HomeBlaze.Storage.Tests` | HomeBlaze.Storage |
| `HomeBlaze.E2E.Tests` | End-to-end Playwright tests |

---

## Abstraction Projects

### HomeBlaze.Abstractions

**Purpose**: Core metadata interfaces used across all layers.

**Contents**:
- `IIconProvider` - Subject icon metadata
- `ITitleProvider` - Subject title metadata
- `KnownAttributes` - Well-known attribute names (e.g., `IsEnabled`)
- `[Operation]` - Mark methods as executable operations
- `[Query]` - Mark methods as read-only queries
- `ISubjectPathResolver` - Paths of subjects and properties (`ResolveSubject`, `GetPath`, `ResolveProperty`), also from the page a subject is on (`ResolveScopedSubject`)
- `PropertyMetadataExtensions` - The state and configuration metadata of a property (`TryGetStateMetadata`, `TryGetConfigurationMetadata`), its display name (`GetDisplayName`), and who may read its value (`IsReadable`, `IsExpressionReadable`)
- `AtomicFile` - Files that are replaced as a whole

**Dependencies**: `Namotion.Interceptor`, `Namotion.Interceptor.Registry` (the metadata is stored as registry attributes)

**Use when**: Any subject needing display metadata.

---

### HomeBlaze.Storage.Abstractions

**Purpose**: Storage system contracts and configuration attributes.

**Contents**:
- `IStorageContainer` - Blob storage abstraction
- `IStorageFile` - File subject interface
- `IConfigurationWriter` - Configuration persistence
- `IMetadataStore`, `IMetadataContainer`, `IMetadataNotesFormat`, `MetadataKeys` - Metadata persistence, the order of children, the checking and rendering of notes and the known keys, in the namespace `HomeBlaze.Storage.Abstractions.Metadata`
- `IConfigurable` - Subjects with persistent config
- `StorageStatus` - Storage connection status
- `[Configuration]` - Property persistence marker
- `[State]` - UI display property marker
- `[FileExtension]` - File type mapping

**Dependencies**: `Namotion.Interceptor`

**Use when**: Building storage backends or configurable subjects.

---

### HomeBlaze.Components.Abstractions

**Purpose**: UI component system contracts.

**Contents**:
- `ISubjectComponent` - Base component interface
- `ISubjectEditComponent` - Editor component interface
- `IPage` - Page component interface
- `[SubjectComponent]` - Component registration attribute
- `SubjectComponentType` - Component type enum (Page, Edit, Widget)
- Navigation types (`NavigationLocation`, `AppBarAlignment`)
- `ISubjectEditService` - Opens the edit dialog of a subject
- `ISubjectOperationService` - Runs an operation of a subject for the viewer
- `IPropertyHistoryViewer` - Opens the history of a property
- `AccessDeniedTexts` - Texts of a control the viewer may not use
- `PermissionsComponentBase` - A component outside a widget host that injects the permissions of the viewer and renders again when they change

**Dependencies**: `HomeBlaze.Abstractions`, `HomeBlaze.Authorization.Abstractions`, `Microsoft.AspNetCore.Components`, `Namotion.Interceptor`, `Namotion.Interceptor.Tracking`, `Namotion.Interceptor.Registry`

**Use when**: Building UI components for subjects.

---

### HomeBlaze.Authorization.Abstractions

**Purpose**: What the person of a circuit may see and do.

**Contents**:
- `IUserPermissions` - Read, write, invoke, administer and history answers per member, scoped per circuit
- `FixedPermissions` - `DenyAll` is the default without sign-in, `Unrestricted` the answer for tools without a person
- `UserPermissionsExtensions` - Answers by subject and method name, and runs an operation only when the viewer may invoke it

**Dependencies**: `HomeBlaze.Abstractions`, `Namotion.Interceptor.Registry`

**Use when**: Building UI components that write properties or run operations.

---

### HomeBlaze.Cameras.Abstractions

**Purpose**: Camera contracts.

**Contents**:
- `ICamera` and the other `ICamera*` interfaces - A camera, its state and its commands
- `IVideoStreamProvider` and the other video types - Live video
- `ICameraViewer` - Shows a camera or any other image source in full screen
- `FragmentedMp4` - Packs H.264 video for a browser

**Dependencies**: `HomeBlaze.Abstractions`

**Use when**: A subject is a camera, or UI works with one.

---

## Service Projects

### HomeBlaze.Services

**Purpose**: Core backend services including component discovery.

**Features**:
- **Root Management**: Load/save subject tree from `Root.json` in the data folder
- **JSON Serialization**: Polymorphic with `"type"` discriminator
- **Type Discovery**: Find types by name or file extension
- **Context Factory**: Create `IInterceptorSubjectContext`
- **Path Resolution**: Subject references to object graph paths
- **Component Registry**: Discover and resolve UI components
- **Property Utilities**: Filter by `[Configuration]`/`[State]`
- **Method Discovery**: Find `[Operation]` and `[Query]` methods on subjects
- **Method Invocation**: Execute operations with parameter conversion
- **Method Properties**: `MethodPropertyInitializer` creates virtual properties for methods, enabling `[PropertyAttribute]` on operations (e.g., `IsEnabled`)
- **Metadata**: Read and search the metadata of subjects and properties, order children and resolve metadata links to what the browser opens, in the namespace `HomeBlaze.Services.Metadata`
- **Display Helpers**: Subject titles and whether the browser shows a property as a value (`HomeBlaze.Services.Display`), and the URLs of the subject browser (`HomeBlaze.Services.Navigation`)
- **Developer Mode**: Toggle developer features (`DeveloperModeService`)

**Dependencies**: `HomeBlaze.Abstractions`, `HomeBlaze.Storage.Abstractions`, `HomeBlaze.Components.Abstractions`, `HomeBlaze.Authorization.Abstractions`

**Use when**: Building headless applications or APIs.

---

### HomeBlaze.Host.Services

**Purpose**: UI rendering support without MudBlazor dependency.

**Features**:
- **Navigation Tree**: The items of the sidebar and the top bar from the subject graph (`NavigationTreeService`), filtered for the viewer (`ViewerNavigation`), see [Navigation](design/navigation.md)
- **Property Panel Layout**: The row layout of the property panel that a browser chose (`PropertyRowLayoutService`) and the grouping of the values and methods of a subject by category (`SubjectMemberGrouping`), in the namespace `HomeBlaze.Host.Services.Display`
- **Registration**: `AddHomeBlazeHostServices` adds these, the component registry and `MetadataLinkResolver` to the base services

**Dependencies**: `HomeBlaze.Services`

**Use when**: Building any UI framework integration.

---

## Storage Projects

### HomeBlaze.Storage

**Purpose**: File-based storage system without UI.

**Features**:
- **Blob Storage**: Local or cloud via FluentStorage
- **Virtual File System**: Folders and files as subjects
- **File Types**: Generic, JSON, Markdown with frontmatter
- **Change Detection**: reconcile passes that FileSystemWatcher events and a periodic timer trigger
- **Metadata**: Metadata files of folders and JSON files, applied to the subjects and written through `IMetadataStore`, and the checking and rendering of notes, in the namespace `HomeBlaze.Storage.Metadata`

**Dependencies**: `HomeBlaze.Services`, `FluentStorage`, `YamlDotNet`

**Use when**: Adding file storage to any application.

---

### HomeBlaze.Storage.Components

**Purpose**: UI components for file storage.

**Features**:
- **Monaco Editor**: Full code editor for files
- **File Icons**: MudBlazor icon mappings
- **File Editors**: Ready-to-use Razor components

**Dependencies**: `HomeBlaze.Storage`, `HomeBlaze.Services`, `MudBlazor`, `BlazorMonaco`

**Use when**: Building Blazor apps with file editing.

---

## UI Projects

### HomeBlaze.Components

**Purpose**: UI components that the projects of HomeBlaze share. Plugins do not reference it.

**Features**:
- **Widgets and Layouts**: The widgets and layouts that pages place
- **Dialogs and Editors**: Subject setup and edit dialogs and the dialogs of operations, in the namespaces `HomeBlaze.Components.Dialogs` and `HomeBlaze.Components.Editors`
- **Inputs**: The expression field, the subject path picker and `MarkdownField`, the Markdown source beside a live preview, in the namespace `HomeBlaze.Components.Inputs`
- **Metadata**: `MetadataSummary`, `MetadataEditDialog`, `MetadataSummaryDialog`, `MetadataTagFilterDialog` and `MetadataEditing`, in the namespace `HomeBlaze.Components.Metadata`

**Dependencies**: `HomeBlaze.Abstractions`, `HomeBlaze.Services`, `HomeBlaze.Authorization`, `HomeBlaze.Storage.Abstractions`, `HomeBlaze.Components.Abstractions`, `MudBlazor`

**Use when**: Building MudBlazor based UI that several HomeBlaze libraries share.

---

### HomeBlaze.History.Components.Shared

**Purpose**: The history chart for HomeBlaze and plugins.

**Features**:
- **`HistoryChartView`**: Draws a `HistoryChartData`: numbers as lines, areas or bars (`HistoryChartLine`) and states as bands (`HistoryChartBand`). It queries nothing, so the caller decides where the points come from
- **Colors**: The chart colors the states of its bands. `HistoryChartPalette` has the line colors

**Dependencies**: `HomeBlaze.Abstractions`, `HomeBlaze.Components.Abstractions`, `HomeBlaze.History.Abstractions`, `MudBlazor`, and `HomeBlaze.Services` internally

**Use when**: A page or widget draws values over time.

---

### HomeBlaze.Cameras.Components

**Purpose**: The UI of any camera. Plugins do not reference it.

**Features**:
- **Camera Tile**: `CameraTile`, a widget with the picture of a camera or any other image source
- **Camera Widget**: One widget for any `ICamera`
- **Full Screen View**: Implements `ICameraViewer`
- **Movement Buttons**: Pan, tilt and zoom an `ICameraMovementController` from the full screen view
- **Live Video**: Plays the video of a camera in the browser

**Dependencies**: `HomeBlaze.Abstractions`, `HomeBlaze.Authorization.Abstractions`, `HomeBlaze.Services`, `HomeBlaze.Cameras.Abstractions`, `HomeBlaze.Components`, `HomeBlaze.Components.Abstractions`, `MudBlazor`

**Use when**: A page or widget shows a camera.

---

### HomeBlaze.Host

**Purpose**: Complete Blazor component library.

**Features**:
- **Subject Browser**: Tree view navigation
- **Property Panel**: Edit subject properties and execute operations
- **Operations UI**: Execute `[Operation]` methods with parameter dialogs
- **Navigation Menu**: Sidebar from subject tree
- **Layout**: Standard application layout
- **Browser Preferences**: Settings a browser remembers across reloads (navigation drawer, property row layout, display time zone), one `homeblaze.<key>` cookie each, read during the prerender so the first paint is already right (`BrowserPreferences`)
- **Camera Viewer**: `AddHomeBlazeHost` adds the `ICameraViewer` of `HomeBlaze.Cameras.Components`

**Dependencies**: `HomeBlaze.Host.Services`, `HomeBlaze.Storage.Components`, `MudBlazor`

**Use when**: Building Blazor applications.

---

### HomeBlaze.Plugins

**Purpose**: Runtime NuGet plugin loading integration.

See [Plugin System Design](design/plugins.md) for full architecture documentation.

**Features**:
- **NuGetPluginProvider**: `[InterceptorSubject]` that loads NuGet plugins at runtime and adds their assemblies to `TypeProvider`; owns plugin configuration (`Plugins`, `Feeds`, `HostPackages`, `HostIdentifier`, `CacheDirectory`) and runtime state (`LoadedPlugins`, `IsRestartRequired`)
- **Plugin**: `[InterceptorSubject]` representing each configured plugin with `[Derived] Title` and a `Remove Plugin` operation
- **Models**: `PluginEntry`, `PluginFeedEntry` DTOs in `HomeBlaze.Plugins.Models` namespace

**Dependencies**: `Namotion.Interceptor`, `Namotion.NuGet.Plugins`, `HomeBlaze.Abstractions`, `HomeBlaze.Services`

**Use when**: Adding runtime NuGet plugin support to a HomeBlaze application.

---

### HomeBlaze (Host)

**Purpose**: Minimal web host composing all modules.

**Features**:
- **DI Composition**: Register all services
- **Blazor Server**: Full application with SignalR
- **App Startup**: Root subject loading

**Dependencies**: `HomeBlaze.Host`, `HomeBlaze.Samples`

**Use when**: Running the full application.

---

## Service Registration

```csharp
// HomeBlaze.Services - Core backend services
services.AddHomeBlazeServices();

// HomeBlaze.Host.Services - UI services (also calls AddHomeBlazeServices)
services.AddHomeBlazeHostServices();

// HomeBlaze.Host - Full Blazor host (also calls AddHomeBlazeHostServices)
services.AddHomeBlazeHost();
```

| Method | Services |
|--------|----------|
| `AddHomeBlazeServices()` | `TypeProvider`, `SubjectTypeRegistry`, `ConfigurableSubjectSerializer`, `SubjectPathResolver` (also as `ISubjectPathResolver`), `RootManager` |
| `AddHomeBlazeHostServices()` | `SubjectComponentRegistry`, `NavigationTreeService`, `ViewerNavigation`, `DeveloperModeService` |
| `AddHomeBlazeHost()` | MudBlazor services + all above |

---

## Usage Scenarios

### Headless/API Application
```
Reference: HomeBlaze.Services + HomeBlaze.Storage
```
- Full domain logic and file storage without UI

### Custom UI Framework (MAUI, WPF)
```
Reference: HomeBlaze.Host.Services + HomeBlaze.Storage
```
- Domain logic + display helpers, implement own UI

### Custom Blazor Application
```
Reference: HomeBlaze.Host
```
- Full Blazor components, extend as needed

### Full HomeBlaze Application
```
Reference: HomeBlaze (host project)
```
- Complete application with all features

---

## Extension Points

### Adding Custom Subjects
1. Create class with `[InterceptorSubject]`
2. Add `[Configuration]` for persistence
3. Add `[State]` for display
4. Add `[Operation]` for executable actions
5. Implement `ITitleProvider`/`IIconProvider`

### Adding Custom Components
1. Create Razor component implementing `ISubjectComponent`
2. Add `[SubjectComponent(SubjectComponentType.Page, typeof(MySubject))]`
3. Auto-discovered and used for that subject

### Adding Custom Modules
1. Reference appropriate layer
2. Add subjects and components
3. Reference from host project

---

## Subject Component System

Subjects can have associated UI components for different purposes. The system automatically discovers and renders the appropriate component based on subject type.

### Component Types

| Type | Purpose | Interface |
|------|---------|-----------|
| `Widget` | Inline visualization (e.g., in markdown) | `ISubjectComponent` |
| `Edit` | Configuration editor dialog | `ISubjectEditComponent` |
| `Page` | Full-page view | `ISubjectComponent` |

### Registering Components

Use `[SubjectComponent]` attribute on Razor components:

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Motor))]
@implements ISubjectComponent

<MudPaper>@MotorSubject?.CurrentSpeed RPM</MudPaper>

@code {
    [Parameter] public IInterceptorSubject? Subject { get; set; }
    private Motor? MotorSubject => Subject as Motor;
}
```

### Rendering Components with `<SubjectComponent>`

Use the `<SubjectComponent>` component to dynamically render any subject's registered component:

```razor
@* Render a subject's widget *@
<SubjectComponent Subject="@motor" Type="SubjectComponentType.Widget" />

@* Render a subject's page component *@
<SubjectComponent Subject="@page" Type="SubjectComponentType.Page" />

@* With component instance binding (for edit dialogs needing validation access) *@
<SubjectComponent Subject="@subject" Type="SubjectComponentType.Edit"
    @bind-ComponentInstance="_editComponent" />
```

The component automatically:
- Looks up the registered component from `SubjectComponentRegistry`
- Renders via `DynamicComponent`
- Shows a warning alert if no component is registered
