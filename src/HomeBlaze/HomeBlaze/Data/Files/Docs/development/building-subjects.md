---
title: Building Custom Subjects
navTitle: Building Subjects
---

# Building Custom Subjects

This guide explains how to create custom subjects for HomeBlaze, using the [Motor example](building-subjects/example.md) as reference.

## What is a Subject?

A **subject** is an intercepted object in the HomeBlaze object graph. Subjects can:
- Have **configuration** properties that persist to JSON
- Have **state** properties that display in the UI
- Have **derived** properties that auto-update when dependencies change
- Implement interfaces for display metadata (title, icon)
- Run background tasks via `BackgroundService`

## Minimal Subject

The simplest subject only needs the `[InterceptorSubject]` attribute:

```csharp
using Namotion.Interceptor.Attributes;

[InterceptorSubject]
public partial class Sensor
{
    public partial double Value { get; set; }
}
```

**Key requirements:**
- Class must be `partial`
- Properties you want tracked must be `partial`
- Add `[InterceptorSubject]` attribute

To build your own device library and run it in your installation, see [Working in a Fork](contributing.md).

## Topics

- [Properties](building-subjects/properties.md): configuration, secrets, state, units, derived properties, property attributes and categories
- [Modeling](building-subjects/modeling.md): child subjects, where values live, display interfaces and the abstraction libraries
- [Operations and Events](building-subjects/operations-and-events.md): operations, queries and events
- [Paths and Services](building-subjects/paths-and-services.md): configuration lifecycle, background services, injected services and paths to other subjects
- [Creating and Editing](building-subjects/creating-and-editing.md): the create dialog, discovery and edit components
- [Widgets](building-subjects/widgets.md): widget and page components, editing on pages and what pages show
- [Content Slots](building-subjects/content-slots.md): widgets that take content from a page
- [Example](building-subjects/example.md): a complete subject, the project structure and the JSON file

## Feature Checklist

Everything a device library can offer. Go through the list before you design one and again before you call it done, and answer each line with yes, no or later, with the reason.

### Project and registration

- **Headless subject project**: the subjects without any UI dependency, registered in a plain .NET host through an `Add...` extension. Every library needs it. See [Subject Project](building-subjects/example.md#subject-project-no-ui).
- **UI project**: a separate project for the Blazor components. Needed for a widget, a Setup or an Edit component. See [UI Project](building-subjects/example.md#ui-project-blazor-components).
- **JSON configuration file**: how a configured device is stored. Every subject that has settings needs its `[Configuration]` properties to round-trip through it. See [JSON Configuration File](building-subjects/example.md#json-configuration-file).
- **App registration**: project references in `HomeBlaze.csproj`, and both the subject and the UI assembly added to the list passed to `TypeProvider.AddAssemblies` in `Program.cs`. Needed for every library that ships with HomeBlaze. See [`Program.cs`](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/HomeBlaze/Program.cs).
- **Tests**: a test project for the device library. Every library needs it. See [Test Project](building-subjects/example.md#test-project).
- **Documentation page**: how a user sets the device up, listed on the start page of the documentation. Every library needs it. See [Documentation Page](building-subjects/example.md#documentation-page).

### Properties

- **Configuration properties**: settings that survive restarts, such as the host address or the poll interval. Needed for everything the user sets. See [Configuration Properties](building-subjects/properties.md#configuration-properties).
- **Secrets**: passwords, API keys and tokens, kept out of the configuration file. Needed when the device or service asks for a login. See [Secret Configuration](building-subjects/properties.md#secret-configuration).
- **State properties and units**: the values the property panel shows, with their formatting and order. Every device needs them. See [State Properties](building-subjects/properties.md#state-properties).
- **History**: state is recorded by default. Needed to switch a noisy value off with `IsHistorized = false` or to record a type of your own with `[Historizable]`. See [History: Recording](../architecture/design/history.md#recording).
- **Cumulative counters**: totals that only grow, such as energy or operating hours. See [Naming Cumulative Properties](building-subjects/properties.md#naming-cumulative-properties).
- **Readings are null until observed**: how a reading behaves before the device reports and while it is offline. Applies to every reading, and implement `ILastUpdatedProvider` where values can get stale. See [Readings Are Null Until Observed](building-subjects/properties.md#readings-are-null-until-observed).
- **Position ranges**: the common order of state across device kinds. Needed for every class with state. See [Position Ranges](building-subjects/properties.md#position-ranges).
- **Derived properties**: values computed from other properties. Needed for flags and sums that the device does not report. See [Derived Properties](building-subjects/properties.md#derived-properties).
- **Range attributes**: the minimum and maximum of a number. Needed for a value that sliders and gauges should show within its range. See [Range Attributes](building-subjects/properties.md#range-attributes).
- **Categories**: headings in the property panel. Needed when a device has many properties or operations. See [Categories](building-subjects/properties.md#categories).

### Modeling

- **Capability interfaces**: the shared interfaces for switches, lights, sensors, energy, media, vehicles, device identity and more, which let dashboards, automations and agents use the device without knowing its type. Needed for every capability that one of them describes. See [Abstraction Libraries](building-subjects/modeling.md#abstraction-libraries).
- **New abstraction interface**: a capability that no shared interface describes yet and that several device kinds can have. See [A New Abstraction Interface](building-subjects/modeling.md#a-new-abstraction-interface).
- **Pairing**: opening a window in which new devices are accepted. Needed for a hub that pairs devices. See [Pairing](building-subjects/modeling.md#pairing).
- **Title and icon**: how an instance appears in the navigation. Every device needs them. See [Display Interfaces](building-subjects/modeling.md#display-interfaces).
- **Child subjects**: a collection of typed children with stable paths. Needed for hubs, bridges and devices with several channels. See [Child Subject Collections](building-subjects/modeling.md#child-subject-collections).
- **Shared child subjects**: one child held by several collections. Needed when a child belongs to a hub and also to a room or an access point. See [Shared Child Subjects](building-subjects/modeling.md#shared-child-subjects).
- **Value placement**: one path per live value, and where grouped values and capability interfaces belong. Needed for every device with child subjects. See [Modeling Subjects](building-subjects/modeling.md#modeling-subjects).

### Behavior

- **Status and connection state**: `IMonitoredService` (`Status`, `StatusMessage`) for a subject that runs, `IConnectionState` (`IsConnected`) for one that connects to something. See [Abstraction Libraries](building-subjects/modeling.md#abstraction-libraries).
- **Background service**: a loop that polls or listens. Needed for every device that reports values on its own. See [Background Services](building-subjects/paths-and-services.md#background-services).
- **Configuration lifecycle**: `IConfigurable`. Needed for every subject that is stored in a configuration file or that a user can create, also when `ApplyConfigurationAsync` has nothing to do. See [Configuration Lifecycle](building-subjects/paths-and-services.md#configuration-lifecycle).
- **Recreating on change**: `[Configuration(RecreateOnChange = true)]`. Needed for a setting that a running instance cannot take over. See [Updating in place or recreating](configurable-subject.md#updating-in-place-or-recreating).
- **Resetting an unreadable value**: `[Configuration(ResetWhenUnreadable = true)]`. Needed for a setting whose old value must not stay in effect when the edited file has a value that cannot be read, such as a list of trusted sources. See [Values That Cannot Be Read](configurable-subject.md#values-that-cannot-be-read).
- **Saving configuration from code**: needed when the subject itself learns something that must survive a restart, such as a new token or a pinned certificate. See [Saving Configuration from Code](building-subjects/paths-and-services.md#saving-configuration-from-code).
- **Constructor injection**: services such as `IHttpClientFactory`, `ILogger<T>` and `TimeProvider`. Needed for every subject that logs, sends requests or measures time. See [Constructor Injection](building-subjects/paths-and-services.md#constructor-injection).
- **Data folder**: a directory of the library. Needed when it keeps files itself, such as a cache of known devices. See [Data Folder](building-subjects/paths-and-services.md#data-folder).
- **References to other subjects**: resolving a configured path. Needed when the subject reads or controls another one. See [Referencing Other Subjects](building-subjects/paths-and-services.md#referencing-other-subjects).
- **Path properties**: a picker for a configured path, and a link to a subject in the property panel. Needed for every property that holds a path. See [Path Properties](building-subjects/paths-and-services.md#path-properties).

### Operations and events

- **Operations and queries**: actions and requests for the UI, automations and agents. Needed for everything a device can be told to do. See [Operations](building-subjects/operations-and-events.md#operations).
- **Confirmation and user interface requirements**: needed for actions that a person must decide on, such as unlocking or installing firmware, or that only a person can complete. See [Operations](building-subjects/operations-and-events.md#operations).
- **Administration**: `RequiresAdministration`, needed for an operation that only an administrator may run, `IsUnfiltered`, needed for a query whose result cannot be filtered by the roles of its caller, and `OperationPurpose.Edit`, needed for an operation that saves what the edit component edits. See [Operations](building-subjects/operations-and-events.md#operations).
- **Delete button**: `OperationPurpose.Delete`. Needed for an operation that removes the subject, such as unpairing a device. See [Operations](building-subjects/operations-and-events.md#operations).
- **Parameter units**: `[OperationParameter(Unit = ...)]`. Needed for a parameter that has a unit, such as a percentage. See [Operations](building-subjects/operations-and-events.md#operations).
- **Internal parts**: `[Browsable(false)]` keeps a method or a type out of the lists of the UI. Needed for a method that only agents call and for a subject that is an internal part of another one. See [Operations](building-subjects/operations-and-events.md#operations).
- **Conditional operations**: disabling a button. Needed for an operation that does not always apply, such as stopping what does not run. See [Conditional Operations](building-subjects/operations-and-events.md#conditional-operations-isenabled).
- **Services in operations**: an operation that needs a service of the caller, such as one that opens a dialog. See [Services as Operation Parameters](building-subjects/operations-and-events.md#services-as-operation-parameters).
- **Methods for child subjects**: a hub that offers operations on its children without their classes declaring them. See [Methods for Child Subjects](building-subjects/operations-and-events.md#methods-for-child-subjects).
- **Events**: discrete occurrences as opposed to state. Needed when something happens that no property holds, such as a button press. See [Publishing Events](building-subjects/operations-and-events.md#publishing-events).
- **Notifications**: a subject that sends messages to a person. Needed for a messaging service. See [Notifications](notifications.md).

### Adding and editing

- **Create dialog**: name, description, group and icon of a type. Needed for every type the user can add. See [Create Dialog](building-subjects/creating-and-editing.md#create-dialog).
- **Automatic discovery of devices**: the create dialog lists the devices found on the network. Needed when the device announces itself (mDNS, SSDP, UDP) or a vendor service lists it. See [Discovery of Devices on the Network](building-subjects/creating-and-editing.md#discovery-of-devices-on-the-network).
- **Hidden types**: keeping child types out of the create dialog, or allowing one instance only. See [Hiding a Type](building-subjects/creating-and-editing.md#hiding-a-type).
- **Edit component**: a configuration form of your own. Needed when the generated properties editor is not enough. See [Edit Components](building-subjects/creating-and-editing.md#edit-components).
- **Setup component**: a form for the creation only. Needed when creating takes other steps than editing, such as a login or pairing with a device. See [Setup Components](building-subjects/creating-and-editing.md#setup-components).

### Pages and UI

- **Widget**: a compact view for Markdown pages and dashboards. Needed for every device that a user puts on a page. See [Widget Components](building-subjects/widgets.md#widget-components).
- **Permissions**: showing values and running operations only as the viewer may. Needed for every widget, page and edit component. See [Permissions](building-subjects/widgets.md#permissions).
- **Page component**: a full-page view. Needed when the property panel and a widget cannot show the subject. See [Page Components](building-subjects/widgets.md#page-components).
- **Editing on pages**: how a widget behaves while a page is edited. Needed for a widget that has controls or can show nothing. See [Editor Support](building-subjects/widgets.md#editor-support).
- **Values shown on pages**: which properties expressions and value widgets show. Needed to keep a value that can hold secrets off pages. See [Properties Shown on Pages](building-subjects/widgets.md#properties-shown-on-pages).
- **History chart**: values over time in a widget or page of your own. Needed when the `HistoryChart` widget of a page cannot show them. See [History Chart](building-subjects/widgets.md#history-chart).
- **Content slots**: a widget that takes text and other widgets from the page. See [Content Slots](building-subjects/content-slots.md#content-slots).
- **Page layout types**: blocks that only lay out a page, which an agent may edit when its roles let it change the text of the page. See [Page Layout Types](building-subjects/widgets.md#page-layout-types).

## Summary

| Attribute | Purpose | Persisted | Displayed |
|-----------|---------|-----------|-----------|
| `[Configuration]` | User-editable settings | Yes | No (unless also `[State]`) |
| `[Configuration(IsSecret = true)]` | Sensitive settings (API keys, passwords) | Yes, in Secrets.json | Never (masked in editor) |
| `[State]` | Live values for display | No | Yes |
| `[Configuration] + [State]` | Editable and displayed, but not writable through MCP's `set_property`, see [AI Agents](../administration/ai-agents.md#tools-and-permissions); expose a write through an operation instead | Yes | Yes |
| `[Configuration] + [SubjectPath]` | Path with a picker, see [Path Properties](building-subjects/paths-and-services.md#path-properties) | Yes | No (unless also `[State]`) |
| `[State] + [SubjectPath(type)]` | Link to the subject at a canonical path, see [Path Properties](building-subjects/paths-and-services.md#path-properties) | No | Yes (as the subject) |
| `[Derived]` | Computed from other properties | No | Only if also `[State]` |
| `[Operation]` | Executable actions from UI | No | Yes (as buttons) |
| `[Category]` on a property or method | Heading in the property panel, see [Categories](building-subjects/properties.md#categories) | No | Yes |
| `[Slot]` | Content that a markdown page fills in | No | Rendered by the widget |
| `[Configuration] + [Slot]` | A slot on a page that a configuration file can also hold, see [Content Slots](building-subjects/content-slots.md#content-slots) | Yes, as configuration in a `*.json` file, never on a page | Rendered by the widget |
| `[DisplayName]`, `[Description]`, `[Category]`, `[SubjectIcon]` | Describe the type in the create dialog | No | In the create dialog |
| `[ExcludeFromCreation]`, `[SingleInstance]` | Hide the type from the create dialog | No | No |

| Interface | Purpose |
|-----------|---------|
| `ITitleProvider` | Display name in navigation |
| `IIconProvider` | Icon in navigation/browser |
| `IConfigurable` | Stored in a configuration file, creatable by a user, and told about configuration changes |
| `ISubjectDiscovery` | Find devices on the network for the create dialog, see [Writing a Subject Discovery](subject-discovery.md) |
| `IMonitoredService` | Background service with status monitoring |
| `IConnectionState` | Connection state tracking (IsConnected) |
| `IHubDevice` | Hub/bridge that manages child devices |
| `IUnknownDevice` | Generic/unrecognized device |
| `IVirtualSubject` | Virtual/computed subject (e.g., rooms, zones) |
