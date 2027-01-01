---
title: Modeling
navTitle: Modeling
---

# Modeling

Where a value lives, how child subjects are held and which interfaces a subject implements. Part of [Building Custom Subjects](../building-subjects.md).

## Child Subject Collections

When a subject owns child subjects (e.g., a bridge owns lights), the collection property type determines how paths are built. Since paths are used as persistent identifiers throughout HomeBlaze (automation rules, dashboards, configuration references), path stability is critical.

**Use `Dictionary<string, T>` when child identity comes from an external system:**

```csharp
[State]
public partial Dictionary<string, HueLightbulb> Lights { get; set; }
// Path: /Devices/Hue/Lights[a1b2c3d4-...], stable across restarts
```

**Use arrays when the index itself is the stable identity:**

```csharp
[State]
public partial ShellyEnergyMeterPhase[] Phases { get; internal set; }
// Path: /Devices/Meter/Phases[0], phase 0 is always the first phase
```

**Use a dictionary with a number as key when the numbers have gaps:**

```csharp
[State]
public partial Dictionary<int, GpioPin> Pins { get; set; }
// Path: /Devices/Gpio/Pins[17], pin 17 is always GPIO 17, whichever pins exist
```

**Rule of thumb:** If reordering or re-discovery could change which item is at index N, use a dictionary with a stable key (e.g., hardware ID, API resource ID, pin number). If the index has inherent meaning and has no gaps (fixed slots, phases), arrays are fine.

**Dictionary keys must be:**
- Stable across restarts and reconnections
- Unique within the collection
- Deterministic (same device always produces the same key)

Good key sources: API resource IDs (GUIDs), hardware serial numbers, MAC addresses. Bad key sources: user-assignable names, discovery order, timestamps.

### Shared Child Subjects

A subject may be held by several collections, for example a light in a bridge's `Lights` and in a room's `Lights`, or a network client in a router's `Clients` and in an access point's `Clients`. Rules:

- **The owning collection adds the subject first and sits at the shallowest level, because the canonical path is the shallowest, then earliest attached.** It creates the subject and adds it to its own collection before any other collection refers to it. A subject with several parents has one path per parent; paths are ordered by depth, with attach order deciding between equally deep ones, and history records values under the first. Above its parent, a path goes through the first parent of each subject, and through a later one only where the first does not lead to the root without passing a subject already on the path, as for a cycle or a parent outside the root. The other collections only refer to it and are replaced when their members change.
- **The subject stays attached until the last collection drops it,** not the first: a subject with several parents detaches only once every collection holding it has dropped it. When the owner drops it, drop it from every other collection in the same update, or it stays attached, referenced by them but orphaned from its owner.
- **Relative paths from a shared subject do not resolve.** A `../` path starting at a subject with several parents resolves to nothing, because its parent is ambiguous.
- **Do not reference a parent through an intercepted property.** An intercepted (partial) property holding a subject reference attaches the referenced subject under the referencing one; only such a property attaches anything. The parent would become a child of its own child, and the two keep each other attached. Keep a back-reference to an owner in a field.

## Modeling Subjects

These rules decide where a value lives and how other code reaches it.

**One live value, one property, one path.** Paths are permanent identifiers: history records values under them, and automations, dashboards and configuration files refer to them, so a live value that appears at two paths is recorded twice and splits its consumers. `[Derived]` is for computed values, such as a flag from a state or a power from voltage and current. It never forwards the value of another subject or gives a live value of the same subject a second name. A static or descriptive value (identity, model, version) may also be exposed under the name a generic interface expects, for example a vehicle's VIN as `SerialNumber`, because it never changes and so has no history to split.

**Group a large device into child subjects, keep a small device flat.** Cohesive groups of a large device may be child subjects, for example the charge, the climate and the body of a vehicle, each one a typed partial property of the device. A small device stays flat and groups its properties with [`[Category]`](properties.md#categories). Repeated instances of one type, such as the phases of a meter or the tires of a vehicle, and separate physical parts are child subjects in any case (see [Child Subject Collections](#child-subject-collections)).

**A capability interface goes on the subject that owns its data.** A battery level of a vehicle that lives in its charge child makes the charge child implement `IBatteryState`, not the vehicle.

**A device-level interface navigates to its capabilities.** When a device interface needs a capability of a child, it exposes it as a typed navigation property, such as `IVehicleChargingState Charge { get; }`. The subject keeps its concretely typed, tracked child property and implements the interface member explicitly with the same name:

```csharp
public interface IElectricVehicle : IVehicle
{
    IVehicleChargingState Charge { get; }
}

[InterceptorSubject]
public partial class MyVehicle : IElectricVehicle
{
    [State(Position = 400)]
    public partial MyChargeState Charge { get; internal set; }  // implements IVehicleChargingState

    IVehicleChargingState IElectricVehicle.Charge => Charge;
}
```

A class-declared property takes the name over an explicit implementation of the same name without a diagnostic, so the metadata keeps exactly one `Charge` entry, the tracked child (see [Interface Default Properties](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/generator.md#interface-default-properties) and NI0061 in the source generator documentation). A capability that not every device has is nullable, such as `IVehicleClimateState? Climate { get; }`, and is `null` when the device does not report it.

**Interfaces specialize by inheritance and never rename a quantity.** `IVehicleChargingState` inherits `IChargingState` and `IBatteryState` instead of declaring its own power or level. A new abstraction reuses the name of an existing property for the same quantity, or inherits the interface that defines it.

## Display Interfaces

Implement these interfaces for UI integration:

### ITitleProvider

```csharp
public partial class Motor : ITitleProvider
{
    [Configuration]
    public partial string Name { get; set; }

    public string? Title => Name;  // Shows in navigation, browser, etc.
}
```

### IIconProvider

```csharp
public partial class Motor : IIconProvider
{
    public string? IconName => "Settings";  // Name of a Material filled icon, shown in navigation, browser, etc.

    [Derived]
    public string? IconColor => Status == MotorStatus.Error ? "Error" : null;  // "Success", "Warning", "Error" or "Default"
}
```

## Abstraction Libraries

HomeBlaze provides several abstraction packages with standard interfaces that subjects can implement. These enable interoperability between plugins. For example, a dashboard can display any subject implementing `ITemperatureSensor`, regardless of which plugin provides it.

### HomeBlaze.Abstractions

Core platform interfaces and attributes:

| Area | Contents |
|------|----------|
| Attributes | `[Configuration]`, `[State]`, `[Operation]`, `[Query]`, `[Slot]`, `[SubjectPath]`, `[SubjectIcon]`, `[ExcludeFromCreation]`, `[SingleInstance]`, `StateUnit` |
| Display | `ITitleProvider`, `IIconProvider` |
| Paths | For a subject that reads for itself, not for what a person is shown, see [Referencing Other Subjects](paths-and-services.md#referencing-other-subjects): `ISubjectPathResolver` with `ResolveSubject`, `GetPath`, `ResolveReadableProperty` for a property whose value is read, `ResolveValue` for a value, and `ResolveProperty` for any property, also a secret one. `ResolveScopedSubject`, `ResolveScopedReadableProperty`, `ResolveScopedValue` and `ResolveScopedProperty` do the same from the page a subject is on |
| Metadata of properties | `TryGetStateMetadata`, `TryGetConfigurationMetadata`, `GetDisplayName`, `IsConfigurationProperty`, `IsReadable`, which says whether a value may be read and shown, and `IsExpressionReadable`, which says whether it also publishes its changes |
| Files | `AtomicFile`, which replaces a file as a whole |
| Images | `IImageProvider`, a subject of any kind that gives a picture on demand, and `Image`, the data of a picture with its content type |
| Lifecycle | `IConfigurable`, `IMonitoredService`, `IServerSubject` |
| Messaging | `IEvent`, `ICommand`, `IEventBus`, `INotificationPublisher` |
| Security | `IAuthenticatedSubject` |
| Networking | `IConnectionState`, `INetworkAdapter`, `INetworkHost`, `INetworkClient`, `MacAddresses`, `MacAddressComparison` |
| Devices | Switches, lighting, covers, locks, energy, media, input devices, vehicles, pairing, device identity (`IDeviceInfo`), software version and updates (`ISoftwareState`), uptime (`IUptimeState`), hubs (`IHubDevice`) |
| Sensors | Temperature, humidity, presence, light, door, rain, soil, power, air quality, water leak, smoke, carbon monoxide, tamper |

Subjects implement these interfaces to declare their capabilities. For example, a Zigbee temperature sensor plugin would implement `ITemperatureSensor`, and a Philips Hue light plugin would implement `ILightbulb` (which composes `ISwitchDevice`, `IBrightnessController`, `IColorController`).

Device interfaces compose small capability interfaces, split into state and controller. A speaker implements `IAudioPlayer`, which composes playback (`IMediaPlaybackState`, `IMediaPlaybackController`), volume (`IVolumeState`, `IVolumeController`) and the current track (`IMediaTrackState`). A device with only some of these, such as a receiver with volume but no playback, implements just the capability interfaces it has.

### HomeBlaze.Storage.Abstractions

Storage contracts: `IStorageContainer`, `IStorageFile`, `IConfigurationWriter`, `IMetadataStore`, `StorageStatus`, `[FileExtension]`.

### HomeBlaze.History.Abstractions

Recorded values: `IHistoryStore`, `HistoryQuery`, `HasHistory` and `GetHistoryPath` for a property, and `GetHistoryStores` with `QueryHistoryAsync` and `GetValueAtAsync`, which read across all stores (`IHistoryStore.QueryAsync` reads only one). The registry comes from the context of the subject, it is no service that a constructor can take:

```csharp
var registry = ((IInterceptorSubject)this).Context.GetService<ISubjectRegistry>();
var series = await registry.GetHistoryStores().QueryHistoryAsync(query, cancellationToken);
```

### HomeBlaze.Cameras.Abstractions

Cameras: `ICamera` composes `ICameraState`, the last picture, and `ICameraController`, which takes a new one. It is an `IImageProvider` as well, so everything that shows a picture can show a camera. HomeBlaze has a widget for every `ICamera`, so a library needs none for its camera. To show its own one instead, it registers that for the class of the camera, not for an interface. A camera with live video also implements `IVideoStreamProvider`, one that pans, tilts or zooms `ICameraMovementController`, and one that reports its position or moves to one `ICameraPositionState` and `ICameraPositionController`. `ICameraViewer` shows a camera or any other image source in full screen to the person who asks for it. `FragmentedMp4` packs H.264 video for a browser.

### HomeBlaze.Components.Abstractions

UI component contracts: `ISubjectComponent`, `ISubjectEditComponent`, `[SubjectComponent]`, `SubjectComponentType`, `AccessDeniedTexts`, the texts of a control the user may not use, and `PermissionsComponentBase`, the base of a component outside a widget host that renders again when the permissions of the user change. It references `HomeBlaze.Authorization.Abstractions`, so a widget library gets `IUserPermissions` through it. A component injects `ISubjectEditService` to let the user edit a subject in the dialog of HomeBlaze, `ISubjectOperationService` to run an operation for the user, and `IPropertyHistoryViewer` to show the history of a property.

### HomeBlaze.Authorization.Abstractions

What the user may do: `IUserPermissions` and `UserPermissionsExtensions`, see [Permissions](widgets.md#permissions).

### HomeBlaze.History.Components.Shared

UI that a component reuses instead of an abstraction: `HistoryChartView`, the history chart of HomeBlaze, see [History Chart](widgets.md#history-chart).

See [Project Structure](../../architecture/project-structure.md) for the full dependency graph between these packages.

## A New Abstraction Interface

Put `[SubjectAbstraction]` and `[Description]` on a new public capability interface. Of the interfaces, the MCP tool `list_types` lists only those with `[SubjectAbstraction]`, with the description (it also lists the registered subject types), so that agents can find the subjects that implement one.

```csharp
[SubjectAbstraction]
[Description("Reports the fill level of a tank.")]
public interface ITankLevelSensor
{
    [State(Unit = StateUnit.Percent)]
    decimal? TankLevel { get; }
}
```

## Pairing

A hub that accepts new devices during a pairing window, such as Z-Wave inclusion or Zigbee permit join, implements `IPairingController`: the state `IsPairing` and the operations `StartPairingAsync`, with an optional duration, and `StopPairingAsync`, all in the category "Pairing". Pairing with a setup code, such as Matter commissioning, is not covered.
