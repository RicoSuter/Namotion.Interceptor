---
title: Building Custom Subjects
navTitle: Building Subjects
---

# Building Custom Subjects

This guide explains how to create custom subjects for HomeBlaze, using the Motor example as reference.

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

## Configuration Properties

Properties marked with `[Configuration]` are persisted to JSON:

```csharp
using HomeBlaze.Abstractions.Attributes;

[InterceptorSubject]
public partial class Motor
{
    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial int TargetSpeed { get; set; }

    [Configuration]
    public partial TimeSpan SimulationInterval { get; set; }
}
```

**When to use:**
- Settings that should survive restarts
- User-configurable values
- Connection strings, intervals, thresholds

### Secret Configuration

For sensitive values like API keys and passwords, use `IsSecret = true`:

```csharp
[Configuration(IsSecret = true)]
public partial string? AppKey { get; set; }
```

Secret configuration properties:
- Must be `string` properties of a subject: any other type, or a secret property of a plain object, throws when the type is read or written
- Are **persisted** to `Secrets.json` in the data folder; the file in `Files/` holds a `$secret:` reference instead (see [Configuration](../administration/configuration.md#data-folder))
- Are **hidden** in the browser property panel
- Show as **masked password fields** in the edit dialog (empty by default, only overwritten when the user enters a new value)
- Are never loaded into the field of an edit component, which stays empty and keeps the stored value when left empty. It offers a way to remove an optional stored secret, such as a checkbox "Remove the stored password", and drops a kept secret when the host or server address changes in the dialog, compared with `HostAddressComparison.AreEqual`, so that the dialog does not send it to the new host. Only the edit dialog does this: an address written another way, such as through a control on a page or in the JSON file, keeps the stored secret, which then goes to the new host. `ShellyDeviceEditComponent` and `MyStromSwitchEditComponent` show the pattern
- **Cannot** be combined with `[State]`: the app throws at startup to prevent accidental exposure

## State Properties

Properties marked with `[State]` are displayed in the UI property panel:

```csharp
[InterceptorSubject]
public partial class Motor
{
    [State("Speed", Position = 1)]
    public partial int CurrentSpeed { get; set; }

    [State(Unit = StateUnit.DegreeCelsius, Position = 2)]
    public partial double Temperature { get; set; }

    [State(IsDiscrete = true, Position = 3)]
    public partial MotorStatus Status { get; set; }
}
```

**State attribute options:**

| Option | Description | Example |
|--------|-------------|---------|
| `Name` | Display name (overrides property name) | `"Speed"` |
| `Position` | Sort position in property panel | `1`, `2`, `3` |
| `Unit` | Formatting unit | `StateUnit.DegreeCelsius` |
| `IsCumulative` | Counter that only grows, see [Naming Cumulative Properties](#naming-cumulative-properties) | `true` for energy meters, rain totals |
| `IsDiscrete` | Discrete variable (binary on/off, every transition matters) vs analog (sensor readings) | `true` for commands, flags |
| `IsEstimated` | Calculated/estimated value | `true` for predictions |
| `IsHistorized` | Whether history records the property, `true` by default, see [History](../architecture/design/history.md#recording) | `false` for a noisy diagnostic value |

A `[State]` property of a type other than a number, `bool`, `string` or enum is recorded only when its type is marked `[Historizable]`, see [Recording](../architecture/design/history.md#recording) for the stored shape and its rules.

**Available units:**

```csharp
public enum StateUnit
{
    Default,                // No formatting
    Percent,                // 0.75 shown as 75%
    DegreeCelsius,          // 23.5 °C
    Watt,                   // 100 W
    Kilowatt,               // 1.5 kW
    WattHour,               // 500 Wh
    Volt,                   // 230 V
    Ampere,                 // 5 A
    Hertz,                  // 50 Hz
    Lumen,                  // 800 lm
    Lux,                    // 500 lx
    Meter,                  // 1.5 m
    Kilometer,              // 12.3 km
    Millimeter,             // 10 mm
    MillimeterPerHour,      // 5 mm/h
    Kilobyte,               // 1024 kB
    KilobytePerSecond,      // 100 kB/s
    MegabitPerSecond,       // 100 Mbit/s
    LiterPerHour,           // 50 l/h
    KilowattHour,           // 500 kWh
    Milliampere,            // 100 mA
    Currency,               // $10.00
    HexColor,               // #FF0000
    MeterPerSecond,         // 3.2 m/s
    Hectopascal,            // 1013 hPa
    Degree,                 // 270° (angles such as wind direction)
    UvIndex,                // 5 UV
    Byte,                   // 512 B
    Kelvin,                 // 1.5 K (temperature differences)
    Minute,                 // 30 min
    Hour,                   // 1234 h
    VoltAmpere,             // 880 VA (apparent power)
    VoltAmpereReactive,     // 1.5 kvar (reactive power)
    VoltAmpereHour,         // 2.5 kVAh (apparent energy)
    VoltAmpereReactiveHour, // 2.5 kvarh (reactive energy)
    AmpereHour,             // 50 Ah (charge, battery capacity)
    WattPerSquareMeter,     // 850 W/m² (irradiance)
    DecibelMilliwatt,       // -75 dBm (received signal strength)
    KilometerPerHour,       // 87 km/h (vehicle speed)
    Bar,                    // 2.9 bar (tire pressure)
    PartsPerMillion,        // 612 ppm (carbon dioxide)
    MicrogramPerCubicMeter, // 12.5 µg/m³ (particulate matter)
    Megahertz               // 80 MHz (Wi-Fi channel width)
}
```

Values are auto-scaled for display within unit families (e.g., 1500 W displays as "1.5 kW", 0.5 A displays as "500 mA"), and a value of 0 keeps the unit of the property (0 km displays as "0 km"). A `Percent` value, state or operation parameter, is a fraction from 0 to 1: it displays as 0 to 100 %, the operation dialog takes 0 to 100 and divides by 100, and the MCP tools `invoke_query` and `invoke_operation` pass the fraction unchanged.

### Naming Cumulative Properties

A property with `IsCumulative = true` is a counter that only grows and is named `Total<Modifier><Quantity>`, with the modifier (such as a direction) before the quantity like in plain English: `TotalConsumedEnergy`, `TotalImportedEnergy`, `TotalExportedEnergy`, `TotalProducedThermalEnergy`, `TotalRain`, `TotalOperatingHours`. The `Total` prefix is reserved for such counters. A value that sums parts at one instant, such as the power or current of all phases of a meter, takes no prefix (`MeasuredPower`, `ElectricalCurrent`), and a value that covers a period, such as a charging session or a day, is not cumulative and does not start with `Total`.

The subject keeps the value from decreasing: if the API reports periodic buckets (daily, monthly) that reset, the subject accumulates them into a true counter and persists the offset via `[Configuration]`. Only a reset of the device or service that owns the counter (for example a reboot that clears it) may restart the value at 0 or step it back once. A consumer that computes deltas, such as the history `Delta` aggregation, counts a drop below half of the previous value as a restart from 0 and a smaller drop as no change. It skips `null` and steps from the last value before it to the first one after it, because the counter keeps counting while its source is offline, so a change of the counter's source to one with another value counts as one such step; see [Query semantics](../architecture/design/history.md#query-semantics).

### Readings Are Null Until Observed

A property that holds a reading of a device or a service, such as a temperature, a power or the state of a door, is nullable and `null` until the subject received the value from its source. A subject must not restore readings at startup from a cache, a file or the history, and should set a reading back to `null` when it knows that its source is offline. [Automations](../administration/automation.md#unknown-values) and page expressions treat `null` as unknown, so a rule over a reading waits after a restart until the device reports. Where values can get stale, implementing `ILastUpdatedProvider` is recommended, so that a rule can check their age, as in `now - /Devices/Meter/LastUpdated < 1m`.

### Interface Inheritance and Attribute Merging

When a class implements an interface with `[State]` properties, the attributes are **merged**. Class values take priority; interface values fill in any fields the class doesn't specify.

This means you can add `Position` on the class without re-specifying `Unit` from the interface:

```csharp
// Interface provides Unit
public interface IPowerSensor
{
    [State(Unit = StateUnit.Watt)]
    decimal? Power { get; }
}

// Class adds Position; Unit is inherited from the interface
[InterceptorSubject]
public partial class MyDevice : IPowerSensor
{
    [State(Position = 1)]
    public partial decimal? Power { get; set; }  // Merged: Position=1, Unit=Watt
}
```

Properties without any `Position` (from class or interface) sort **last** in the UI panel.

### Position Ranges

HomeBlaze abstraction interfaces use reserved position ranges to ensure consistent default ordering when a device implements multiple interfaces:

| Range | Kind of property | Examples |
|-------|------------------|---------|
| 0–99 | Device-specific primary (custom per class) | Pin number, enabled state |
| 100–199 | Primary device function | Switch on/off, brightness, cover position |
| 200–299 | Sensor measurements | Temperature, humidity, presence |
| 300–399 | Power & energy | Power, energy, voltage, current |
| 400–499 | Device-specific details | Uptime, source, firmware |
| 800–849 | Device identity | Manufacturer, model, serial number |
| 850–899 | Software & networking | Firmware version, IP address |
| 900–999 | Connection & service status | IsConnected, Status, StatusMessage |

Concrete classes can override interface positions via the merge. Use ranges 0–99 and 400–499 for class-specific properties.

## Derived Properties

Properties marked with `[Derived]` auto-update when their dependencies change:

```csharp
[InterceptorSubject]
public partial class Motor
{
    [Configuration]
    public partial int TargetSpeed { get; set; }

    [State]
    public partial int CurrentSpeed { get; set; }

    [Derived]
    [State("Delta")]
    public int SpeedDelta => TargetSpeed - CurrentSpeed;

    [Derived]
    [State("At Target")]
    public bool IsAtTargetSpeed => Math.Abs(SpeedDelta) < 50;
}
```

**Key points:**
- Must be expression-bodied (`=>`) or have only a getter
- Cannot be `partial` (they're computed, not stored)
- Can combine with `[State]` to display in UI
- Computes a value; it never forwards a value of another subject or renames a live value, see [Modeling Subjects](#modeling-subjects)
- Automatically recalculates when `TargetSpeed` or `CurrentSpeed` changes
- Reads another subject through intercepted properties or through a field that holds its owner (see [Shared Child Subjects](#shared-child-subjects)). Through a field that holds any other subject, it stops following that subject once the subject is detached and attached again while this one stays attached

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

**Group a large device into child subjects, keep a small device flat.** Cohesive groups of a large device may be child subjects, for example the charge, the climate and the body of a vehicle, each one a typed partial property of the device. A small device stays flat and groups its properties with [`[Category]`](#categories). Repeated instances of one type, such as the phases of a meter or the tires of a vehicle, and separate physical parts are child subjects in any case (see [Child Subject Collections](#child-subject-collections)).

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
}
```

## Create Dialog

Every registered, non-abstract subject type that implements `IConfigurable` is offered in the create dialog, which is opened from a storage folder, from the markdown editor and from the grid and canvas layouts. The dialog shows a searchable list of types with a group sidebar, and then a configure page for the chosen type. The configure page shows the type's Setup component when it has one, otherwise its Edit component, and otherwise the generated properties editor for its `[Configuration]` properties. The generated editor has no field for a property that holds subjects, such as a slot or a nested configuration subject; such a subject is edited in its own dialog, opened from the subject browser. Setup and Edit components receive `IsCreating = true`. "Back" on the configure page returns to the list. Typing in the search box selects the group "All" so that a match is never hidden behind a group that was selected before, and selecting a group during a search narrows the matches to it.

A Discover page lists the devices found on the network, and picking one opens the configure page filled in from the device. Opened from a storage folder, the dialog returns to the Discover page after each Create from a found device, see [Creating several devices](../architecture/design/discovery.md#creating-several-devices). A type takes part with a subject discovery, see [Writing a Subject Discovery](subject-discovery.md).

The dialog describes a type with attributes on the class. All of them are optional:

| Attribute | Purpose | Without it |
|-----------|---------|------------|
| `[DisplayName("Motor")]` | Title in the list and in the dialog title, in sentence case | Class name split into words in sentence case: `ShellyDevice` becomes "Shelly device" and `HTTPServer` becomes "HTTP server" |
| `[Description("...")]` | One sentence below the title, also searched | No description |
| `[Category("Samples")]` | Group in the sidebar, see [Groups](#groups) | Group "Other", listed last |
| `[SubjectIcon("Settings")]` | Icon in the list, using the same names as `IIconProvider.IconName`. An unknown icon name shows the generic article icon | Icon of the group for a [built-in group](#groups), otherwise a generic icon |

`[DisplayName]`, `[Description]` and `[Category]` come from `System.ComponentModel`, `[SubjectIcon]` from `HomeBlaze.Abstractions.Attributes`. The create dialog attributes, including the two under [Hiding a Type](#hiding-a-type), are read from the class itself and are not inherited from a base class.

```csharp
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

[Category("Samples")]
[Description("Simulated motor with speed control and temperature monitoring")]
[DisplayName("Motor")]
[SubjectIcon("Settings")]
[InterceptorSubject]
public partial class Motor : BackgroundService, IConfigurable
{
    // ...
}
```

`[SubjectIcon]` is needed in addition to `IIconProvider` because the dialog has no instance to ask, and an instance's icon often depends on its state.

### Groups

A type belongs to exactly one group, the one that its `[Category]` names. The sidebar lists the groups alphabetically, with "Other" last. Use the built-in group that says what the type is for:

| Group | Use it for |
|-------|------------|
| Climate | Heating, cooling and weather |
| Dashboard | Layouts and the widgets that are placed in them |
| Energy | Inverters, energy meters, batteries and vehicle chargers |
| Hardware | Local hardware access, such as GPIO pins |
| History | Stores that record history |
| Integrations | Connections to external systems, such as an OPC UA client or server |
| Lighting | Lights and lighting bridges |
| Media | Audio and video players |
| Samples | Examples and simulated devices |
| Switches | Switches, relays and smart plugs |
| System | Parts of HomeBlaze itself, such as storage and plugins |
| Vehicles | Cars and other vehicles, and the accounts that hold them |

When none of them fits, name a new group in `[Category]`. Using the name is all it takes to create the group, and group names are compared ignoring case. A type in such a group that sets no `[SubjectIcon]` gets a generic icon.

On a property or a method, `[Category]` names a [category](#categories) of the property panel instead.

### Name of a New Subject

Where the new subject needs a name, the dialog asks for it on the configure page and suggests the class name, with a number appended when it is already used (`Motor`, `Motor2`). A name that already exists in the same place is rejected, and the messages name the field by its label ("This file name is already used").

- In a storage folder the field is labelled "File name" and shows the suffix `.json`. The file name is part of the subject's path, and the path is its ID, so it should not be changed later.
- In the markdown editor the field is labelled "Block name" and has no suffix. It becomes the `#name` of the new block, so it must also be a valid block name: it starts with a letter or `_` and contains only letters, digits, `_` and `-`.
- The grid and canvas layouts ask for no name.

### Hiding a Type

Two attributes from `HomeBlaze.Abstractions.Attributes` control whether a type is offered:

- `[ExcludeFromCreation]`: the type is never offered. Use it for a type that only exists as part of another subject, such as the cell of a grid.
- `[SingleInstance]`: the type is offered only while no instance of it exists in the subject graph. An instance of a derived type does not count.

```csharp
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

[ExcludeFromCreation]
[InterceptorSubject]
public partial class GridCell : IConfigurable
{
    // ...
}
```

## Configuration Lifecycle

Implement `IConfigurable` to react when configuration changes:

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

## Operations

Methods marked with `[Operation]` become executable from the UI. Operations are actions with side effects like starting a process, resetting state, or sending commands.

```csharp
using HomeBlaze.Abstractions.Attributes;

[InterceptorSubject]
public partial class Motor
{
    [State]
    public partial int TargetSpeed { get; set; }

    [State]
    public partial MotorStatus Status { get; set; }

    [Operation(Title = "Set Speed", Description = "Sets the motor target speed", Position = 1)]
    public void SetTargetSpeed(int speed)
    {
        TargetSpeed = Math.Clamp(speed, 0, 3000);
    }

    [Operation(Title = "Emergency Stop", Position = 2)]
    public void EmergencyStop()
    {
        TargetSpeed = 0;
        Status = MotorStatus.Stopped;
    }

    [Query(Title = "Get Diagnostics", Position = 3)]
    public MotorDiagnostics GetDiagnostics()
    {
        return new MotorDiagnostics { Status = Status, Speed = TargetSpeed };
    }

    [Operation(Title = "Run Test", RequiresConfirmation = true, Position = 4)]
    public async Task RunTestAsync(int speed, int durationSeconds, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationSeconds);

        var previousSpeed = TargetSpeed;
        TargetSpeed = speed;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(durationSeconds), cancellationToken);
        }
        finally
        {
            TargetSpeed = previousSpeed; // also when the run is canceled
        }
    }
}
```

**Operation attribute options:**

| Option | Description | Example |
|--------|-------------|---------|
| `Title` | Display name (defaults to method name without "Async") | `"Set Speed"` |
| `Description` | Help text shown in the operation dialog and returned to agents by MCP `list_methods`, so write it to stand alone | `"Sets the motor target speed"` |
| `Icon` | MudBlazor icon name | `"Speed"`, `"Stop"` |
| `Position` | Sort position in operations list | `1`, `2`, `3` |
| `RequiresConfirmation` | Show confirmation dialog before executing | `true` |
| `RequiresUserInterface` | Only a person at a user interface can complete the operation, for example because it opens a dialog | `true` |
| `RequiresAdministration` | The operation changes what the application is or who may use it, such as creating subjects or managing users. Only a full administrator runs it, and agents, automations and MCP clients never do. Inherited like confirmation | `true` |
| `Purpose` | What the operation is for. `OperationPurpose.Delete` makes it the subject's Delete button in the browser and `OperationPurpose.Edit` its Edit button instead of an operation button | `OperationPurpose.Delete` |

**Key points:**
- Operations appear as buttons in the subject's property panel, grouped by [category](#categories)
- Parameters with supported types (primitives, enums, nullable variants) show input dialogs
- Async methods are supported and show a progress indicator
- Methods returning values display the result in a dialog
- Errors are caught and shown in an error dialog
- Operations with `RequiresConfirmation = true` show a confirmation dialog first and cannot be called through MCP, see [AI Agents](../administration/ai-agents.md#tools-and-permissions). Use it for operations a person must decide on, such as unlocking, rebooting or installing code
- Confirmation is inherited: an implementation of an interface operation or an override of a base class operation that requires confirmation requires it too, also with its own `[Operation]`, and a `[Query]` in its place becomes an operation that requires confirmation
- Do not require confirmation for safety actions such as an emergency stop; agents must be able to call them
- Operations with `RequiresUserInterface = true` run from the UI as usual, but MCP and agents neither list nor call them, and automations neither offer nor call them, such as **Create** of a storage and its folders, which opens the create dialog. The requirement is inherited like confirmation
- An operation with `Purpose = OperationPurpose.Delete` deletes or removes the subject. The subject browser shows it as the Delete button of the subject's pane, asks for confirmation before it runs it, whether or not it sets `RequiresConfirmation`, and leaves it out of the operation buttons. The confirmation asks "Delete '<name>'?", followed by the operation's `Description` when it has one, so the description should read as a sentence and can name a consequence of the delete. The button is disabled while the operation is, see [Conditional Operations](#conditional-operations-isenabled). Agents see it as an ordinary operation, so `RequiresConfirmation` and `RequiresUserInterface` still decide whether they may call it. It must take no parameter that requires input, otherwise the purpose is ignored. `Purpose` comes from the `[Operation]` attribute of the method itself and, unlike `RequiresConfirmation`, is not inherited: an override or implementation with its own `[Operation]` has only the purpose it sets itself. A subject stored in a file of a storage gets a `Delete` operation from the storage, which requires confirmation, unless it has a delete operation of its own, and so does a folder of a storage, which is enabled only while the folder is empty
- An operation with `Purpose = OperationPurpose.Edit` saves what the subject's [Edit component](#edit-components) edits, which it takes as its parameters. The subject browser shows the Edit button to a person who may run it while it is enabled, the button opens the Edit component, and the component saves by running it through `TryInvokeAsync`, see [Permissions](#permissions). The Edit component writes only through the operation and never assigns a member itself. When it has shown a refusal or failure itself, such as through `OperationInvoker.InvokeAsync`, its `SaveAsync` throws `ReportedSaveFailureException`, so that the edit panel keeps the dialog open without reporting it again; the panel reports any other exception. The operation must also persist the subject itself, such as through a store it takes from services: after a save through it, the edit panel does not persist the configuration that contains the subject. It is left out of the operation buttons. Use it for a subject without `[Configuration]` properties whose Edit component changes other members: a subject with `[Configuration]` properties needs a full administrator who may write every one of them to be edited, whatever its Edit operation allows

**Query attribute options:**

`[Query]` takes `Title`, `Description`, `Icon` and `Position` as an operation does, and:

| Option | Description | Example |
|--------|-------------|---------|
| `IsUnfiltered` | The query returns data of other subjects that it cannot filter by the roles of its caller, such as `Get Recent Logs` and `Get Recent Events` of the host system. It is tagged with the opt-in tag `unfiltered`, so only a role that names that tag runs it, see [Unfiltered Queries](../administration/authorization.md#unfiltered-queries). Inherited like confirmation, so an override keeps it | `true` |

- Prefer a query that filters: one that returns values of other members takes `[FromServices] IUserPermissions` and leaves out what its caller may not read, see [Permissions](#permissions). Set `IsUnfiltered` only when its result cannot be filtered that way, such as log lines whose text may hold any value

**Browsable:**

`[Browsable(false)]` from `System.ComponentModel` keeps a method or a subject type out of the lists of user interfaces, and is no access control:

- On an `[Operation]` or `[Query]`, also on an interface method it implements or a method it overrides, the method is not shown as a button and not offered by the path picker, the widget pickers or the operation picker of automations. It stays part of the subject's API: agents list and call it, and a path that a person types into a widget still runs it. Who may run it is decided by roles, see [Authorization](../administration/authorization.md). Use `[Browsable(false)]` for a method that gives an agent what a person does through other controls, such as `GetOrder` and `SetOrder` of a folder, whose order people change by dragging. Besides the roles of the agent, only `RequiresConfirmation`, `RequiresAdministration` and `RequiresUserInterface` keep an operation from agents
- On a subject class, the subjects of that type and of the types derived from it are internal parts of another subject. They are not listed or counted as children in the browser, not offered by the pickers, not walked by the navigation, and not listed by MCP `browse`, `search` and `list_types`, but are still reached by their path

**Supported parameter types:**
- `string`, `int`, `long`, `double`, `float`, `decimal`, `bool`
- `DateTime`, `DateTimeOffset`, `Guid`, `TimeSpan`
- Nullable versions of the above (`int?`, `bool?`, etc.)
- Enums and nullable enums
- Objects such as records: a form per member, or a JSON field when a member is not a supported type or the parameter is nullable

**Parameter units:**

`[OperationParameter(Unit = ...)]` gives a parameter a `StateUnit`. The operation dialog shows the unit after the input, and MCP `list_methods` returns it in the parameter's `description`.

```csharp
[Operation(Title = "Set Volume", Description = "Sets the volume of this player.")]
public Task SetVolumeAsync([OperationParameter(Unit = StateUnit.Percent)] decimal volume, CancellationToken cancellationToken)
```

A `Percent` parameter is a fraction from 0 to 1, as described under units above: the dialog takes 0 to 100 and divides by 100, while agents pass the fraction. The description is shown to both, so it leaves the numeric range to the unit instead of stating "0 to 1".

**Parameter editors:**

`[OperationParameter(Editor = "...")]` names the editor the operation dialog enters the parameter with, in place of the field of its type, such as `AuthorizationParameterEditors.RoleNames`, the role picker of "Add User" and "Set Roles". An editor is a component derived from `MethodParameterEditor` and registered with `services.AddMethodParameterEditor<TEditor>(name)`; it reports the value of the parameter type through `ValueChanged`. Without an editor registered under the name, the dialog shows the field of the type. Agents never see the editor and pass the value as for its type.

`[OperationParameter(InitialValueProperty = nameof(...))]` names a property of the same subject whose current value prefills the parameter when the operation is run from the user interface, such as the current roles of a user in "Set Roles" and their display name in "Set Display Name". The value is prefilled only when the person may read the property; a collection prefills an array parameter with its items. Agents are not affected.

**Operations vs Configuration:**
- Use `[Configuration]` for values that should persist and can be edited at any time
- Use `[Operation]` for one-time actions that execute immediately

### Conditional Operations (IsEnabled)

Use `[PropertyAttribute]` with `KnownAttributes.IsEnabled` to conditionally enable/disable operation buttons based on runtime state:

```csharp
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Registry.Attributes;

[InterceptorSubject]
public partial class Server
{
    [State]
    public partial ServiceStatus Status { get; set; }

    [Operation(Title = "Start", Position = 1)]
    public Task StartAsync() { /* ... */ }

    [Derived]
    [PropertyAttribute("Start", KnownAttributes.IsEnabled)]
    public bool Start_IsEnabled => Status == ServiceStatus.Stopped || Status == ServiceStatus.Error;

    [Operation(Title = "Stop", Position = 2)]
    public Task StopAsync() { /* ... */ }

    [Derived]
    [PropertyAttribute("Stop", KnownAttributes.IsEnabled)]
    public bool Stop_IsEnabled => Status == ServiceStatus.Running;
}
```

**Key points:**
- The property attribute name (e.g., `"Start"`) must match the method name without the `Async` suffix
- The `IsEnabled` property should be `[Derived]` so it automatically updates when dependencies change
- When `IsEnabled` is `false`, the button is disabled in the UI
- The attribute name is `IsEnabled`, without the `HomeBlaze:` prefix of the HomeBlaze metadata: it describes the operation itself, so an external source can provide it and a connector that exports attributes shows it under this name
- The button renders again by itself when the derived property changes, because its render read it
- A `[PropertyAttribute("Start", KnownAttributes.DisabledReason)]` string property, also `[Derived]`, says why an operation is disabled: the button shows it as its tooltip. A reason disables the operation by itself, so an operation with a reason needs no `IsEnabled` property. Return null while the operation is enabled

## Categories

`[Category("...")]` from `System.ComponentModel` on a `[State]` property or on an `[Operation]` or `[Query]` method puts it under a heading of that name in the property panel, below the members without a category.

```csharp
[State("Speed", Position = 3)]
[Category("Speed")]
public partial int CurrentSpeed { get; set; }

[Operation(Title = "Set Speed", Position = 1)]
[Category("Speed")]
public void SetTargetSpeed(int speed) { /* ... */ }
```

- Categories are ordered by the lowest `Position` of their state properties. Categories with only methods come last, and names break ties.
- A `[Category]` on an interface member applies to the class member that implements it. One on the class member wins, and `[Category("")]` there removes the category. The shared interfaces in `HomeBlaze.Abstractions` carry "Device", "Network", "Light", "Playback", "Volume", "Track", "Lock", "Door", "Charging", "Climate", "Vehicle" and "Pairing" this way.
- Names are case-sensitive. .NET shows "Default" as "Misc", "Config" as "Configurations", "DragDrop" as "Drag Drop" and "WindowStyle" as "Window Style".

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

## Property Attributes

Add metadata to properties using `[PropertyAttribute]`:

```csharp
[InterceptorSubject]
public partial class Motor
{
    [Configuration]
    [State("Target")]
    public partial int TargetSpeed { get; set; }

    [PropertyAttribute(nameof(TargetSpeed), KnownAttributes.Minimum)]
    public partial int TargetSpeed_Minimum { get; set; }

    [PropertyAttribute(nameof(TargetSpeed), KnownAttributes.Maximum)]
    public partial int TargetSpeed_Maximum { get; set; }
}
```

This associates `TargetSpeed_Minimum` and `TargetSpeed_Maximum` as metadata for `TargetSpeed`.

### Range Attributes

`KnownAttributes.Minimum` and `KnownAttributes.Maximum` give a number property its range, declared as above. A widget that shows or sets a number within a range reads them when the page sets no range of its own, and only when their value is a number and the viewer may read them; [Ranges](../administration/widgets/basics.md#ranges) has the order in which the widget looks for each end, including the range 0 to 1 of a property with `StateUnit.Percent`. Like `KnownAttributes.IsEnabled` and unlike `State` and `Configuration`, they have no `HomeBlaze:` prefix: they describe the value and not how HomeBlaze shows it, so they read naturally where a connector exports the property, and an external source can provide them under the same name.

## Complete Example: Motor

```csharp
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Samples;

[Category("Samples")]
[Description("Simulated motor with speed control and temperature monitoring")]
[DisplayName("Motor")]
[SubjectIcon("Settings")]
[InterceptorSubject]
public partial class Motor : BackgroundService, IConfigurable, ITitleProvider, IIconProvider
{
    // Configuration (persisted to JSON)

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    [State("Target", Position = 2)]
    [Category("Speed")]
    public partial int TargetSpeed { get; set; }

    [PropertyAttribute(nameof(TargetSpeed), KnownAttributes.Minimum)]
    public partial int TargetSpeed_Minimum { get; set; }

    [PropertyAttribute(nameof(TargetSpeed), KnownAttributes.Maximum)]
    public partial int TargetSpeed_Maximum { get; set; }

    [Configuration]
    public partial TimeSpan SimulationInterval { get; set; }

    // Live state (not persisted)

    [State("Speed", Position = 3)]
    [Category("Speed")]
    public partial int CurrentSpeed { get; set; }

    [State(Unit = StateUnit.DegreeCelsius, Position = 4)]
    public partial double Temperature { get; set; }

    [State(Position = 1)]
    public partial MotorStatus Status { get; set; }

    // Derived properties

    [Derived]
    [State("Delta", Position = 5)]
    [Category("Speed")]
    public int SpeedDelta => TargetSpeed - CurrentSpeed;

    [Derived]
    [State("At Target", Position = 6)]
    [Category("Speed")]
    public bool IsAtTargetSpeed => Math.Abs(SpeedDelta) < 50;

    // Display interfaces

    public string? Title => Name;
    public string? IconName => "Settings";

    // Constructor with defaults

    public Motor()
    {
        Name = string.Empty;
        TargetSpeed = 0;
        TargetSpeed_Minimum = 0;
        TargetSpeed_Maximum = 3000;
        SimulationInterval = TimeSpan.FromSeconds(1);
        Status = MotorStatus.Stopped;
    }

    // Background execution

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Status = MotorStatus.Starting;
        await Task.Delay(500, stoppingToken);
        Status = MotorStatus.Running;

        while (!stoppingToken.IsCancellationRequested)
        {
            // Simulate speed approaching target
            if (CurrentSpeed < TargetSpeed)
                CurrentSpeed = Math.Min(CurrentSpeed + 50, TargetSpeed);
            else if (CurrentSpeed > TargetSpeed)
                CurrentSpeed = Math.Max(CurrentSpeed - 50, TargetSpeed);

            // Simulate temperature based on speed
            Temperature = 25.0 + (CurrentSpeed / 1000.0 * 20.0);

            await Task.Delay(SimulationInterval, stoppingToken);
        }

        Status = MotorStatus.Stopped;
    }

    // Configuration lifecycle

    public Task ApplyConfigurationAsync(CancellationToken ct = default)
    {
        // React to configuration changes if needed
        return Task.CompletedTask;
    }
}

public enum MotorStatus
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Error
}
```

## Project Structure

**Recommended:** Separate subject implementation from UI components into different projects.

```
MyModule/
+-- MyModule/                    # Subject implementations (no UI)
+-- MyModule.Blazor/             # Blazor components for subjects
```

### Subject Project (No UI)

The subject project should only depend on `Namotion.Interceptor` and optionally `HomeBlaze.Abstractions`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <!-- Core interception - required -->
    <ProjectReference Include="..\Namotion.Interceptor\Namotion.Interceptor.csproj" />
    <ProjectReference Include="..\Namotion.Interceptor.Generator\Namotion.Interceptor.Generator.csproj"
                      OutputItemType="Analyzer" ReferenceOutputAssembly="false" />

    <!-- HomeBlaze integration - for [Configuration], [State], ITitleProvider, etc. -->
    <ProjectReference Include="..\HomeBlaze.Abstractions\HomeBlaze.Abstractions.csproj" />

    <!-- Optional: For BackgroundService base class -->
    <PackageReference Include="Microsoft.Extensions.Hosting.Abstractions" Version="10.*" />
  </ItemGroup>
</Project>
```

**Why separate?**
- Subject libraries must work in a plain .NET host without HomeBlaze, registered through their `Add...` service collection extension, for headless scenarios (APIs, console apps, background services)
- No dependency on Blazor, MudBlazor, or any UI framework
- Easier testing without UI dependencies
- Cleaner dependency graph

### UI Project (Blazor Components)

Create a separate project for Blazor components that visualize or edit your subjects:

```xml
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <!-- Reference your subject project -->
    <ProjectReference Include="..\MyModule\MyModule.csproj" />

    <!-- HomeBlaze UI infrastructure -->
    <ProjectReference Include="..\HomeBlaze.Host\HomeBlaze.Host.csproj" />
  </ItemGroup>
</Project>
```

### Example: Motor Module Structure

```
HomeBlaze.Samples/           # Subject implementations
    Motor.cs                 # [InterceptorSubject] class
    MotorStatus.cs          # Enum

HomeBlaze.Samples.Blazor/    # UI components (optional)
    MotorDashboard.razor    # Custom visualization
    MotorEditComponent.razor # Custom editor
```

The `HomeBlaze.Samples` project has no Blazor dependencies - it can run in any .NET application. The optional `.Blazor` project adds rich UI when running in HomeBlaze

## JSON Configuration File

Subjects are configured via JSON files. The Motor would be saved as:

```json
{
  "$type": "HomeBlaze.Samples.Motor",
  "Name": "Pump Motor",
  "TargetSpeed": 1500,
  "SimulationInterval": "00:00:01"
}
```

Only `[Configuration]` properties are persisted. The `$type` field enables polymorphic deserialization.

## Summary

| Attribute | Purpose | Persisted | Displayed |
|-----------|---------|-----------|-----------|
| `[Configuration]` | User-editable settings | Yes | No (unless also `[State]`) |
| `[Configuration(IsSecret = true)]` | Sensitive settings (API keys, passwords) | Yes, in Secrets.json | Never (masked in editor) |
| `[State]` | Live values for display | No | Yes |
| `[Configuration] + [State]` | Editable and displayed, but not writable through MCP's `set_property`, see [AI Agents](../administration/ai-agents.md#tools-and-permissions); expose a write through an operation instead | Yes | Yes |
| `[Configuration] + [SubjectPath]` | Path with a picker, see [Path Properties](#path-properties) | Yes | No (unless also `[State]`) |
| `[State] + [SubjectPath(type)]` | Link to the subject at a canonical path, see [Path Properties](#path-properties) | No | Yes (as the subject) |
| `[Derived]` | Computed from other properties | No | Only if also `[State]` |
| `[Operation]` | Executable actions from UI | No | Yes (as buttons) |
| `[Category]` on a property or method | Heading in the property panel, see [Categories](#categories) | No | Yes |
| `[Slot]` | Content that a markdown page fills in | No | Rendered by the widget |
| `[Configuration] + [Slot]` | A slot on a page that a configuration file can also hold, see [Content Slots](#content-slots) | Yes, as configuration in a `*.json` file, never on a page | Rendered by the widget |
| `[DisplayName]`, `[Description]`, `[Category]`, `[SubjectIcon]` | Describe the type in the create dialog | No | In the create dialog |
| `[ExcludeFromCreation]`, `[SingleInstance]` | Hide the type from the create dialog | No | No |

| Interface | Purpose |
|-----------|---------|
| `ITitleProvider` | Display name in navigation |
| `IIconProvider` | Icon in navigation/browser |
| `IConfigurable` | React to configuration changes |
| `IMonitoredService` | Background service with status monitoring |
| `IConnectionState` | Connection state tracking (IsConnected) |
| `IHubDevice` | Hub/bridge that manages child devices |
| `IUnknownDevice` | Generic/unrecognized device |
| `IVirtualSubject` | Virtual/computed subject (e.g., rooms, zones) |

---

## Abstraction Libraries

HomeBlaze provides several abstraction packages with standard interfaces that subjects can implement. These enable interoperability between plugins. For example, a dashboard can display any subject implementing `ITemperatureSensor`, regardless of which plugin provides it.

### HomeBlaze.Abstractions

Core platform interfaces and attributes:

| Area | Contents |
|------|----------|
| Attributes | `[Configuration]`, `[State]`, `[Operation]`, `[Query]`, `[Slot]`, `[SubjectPath]`, `[SubjectIcon]`, `[ExcludeFromCreation]`, `[SingleInstance]`, `StateUnit` |
| Display | `ITitleProvider`, `IIconProvider` |
| Lifecycle | `IConfigurable`, `IMonitoredService`, `IServerSubject` |
| Messaging | `IEvent`, `ICommand`, `IEventBus`, `INotificationPublisher` |
| Security | `IAuthenticatedSubject` |
| Networking | `IConnectionState`, `INetworkAdapter`, `INetworkHost`, `INetworkClient`, `MacAddresses`, `MacAddressComparison` |
| Devices | Switches, lighting, covers, locks, energy, media, input devices, vehicles, pairing |
| Sensors | Temperature, humidity, presence, light, door, rain, soil, power, camera, air quality, water leak, smoke, carbon monoxide, tamper |

Subjects implement these interfaces to declare their capabilities. For example, a Zigbee temperature sensor plugin would implement `ITemperatureSensor`, and a Philips Hue light plugin would implement `ILightbulb` (which composes `ISwitchDevice`, `IBrightnessController`, `IColorController`).

Device interfaces compose small capability interfaces, split into state and controller. A speaker implements `IAudioPlayer`, which composes playback (`IMediaPlaybackState`, `IMediaPlaybackController`), volume (`IVolumeState`, `IVolumeController`) and the current track (`IMediaTrackState`). A device with only some of these, such as a receiver with volume but no playback, implements just the capability interfaces it has.

### HomeBlaze.Storage.Abstractions

Storage contracts: `IStorageContainer`, `IStorageFile`, `IConfigurationWriter`, `IMetadataStore`, `StorageStatus`, `[FileExtension]`.

### HomeBlaze.Components.Abstractions

UI component contracts: `ISubjectComponent`, `ISubjectEditComponent`, `[SubjectComponent]`, `SubjectComponentType`, `AccessDeniedTexts`, the texts of a control the user may not use, and `PermissionsComponentBase`, the base of a component outside a widget host that renders again when the permissions of the user change. It references `HomeBlaze.Authorization.Abstractions`, so a widget library gets `IUserPermissions` through it.

### HomeBlaze.Authorization.Abstractions

What the user may do: `IUserPermissions` and `UserPermissionsExtensions`, see [Permissions](#permissions).

See [Project Structure](../architecture/project-structure.md) for the full dependency graph between these packages.

---

## Advanced Patterns

### Constructor Injection

Subjects can inject services via constructor. The system uses `ActivatorUtilities.CreateInstance` to resolve dependencies from the DI container. This also holds for a subject that is nested in the configuration of another subject, for example the child of a grid cell, and for a subject that a block on a markdown page creates.

**Basic pattern** (HomeBlaze services only):

```csharp
[InterceptorSubject]
public partial class Widget : IConfigurable
{
    private readonly SubjectPathResolver _pathResolver;
    private readonly RootManager _rootManager;

    [Configuration]
    public partial string Path { get; set; }

    public Widget(SubjectPathResolver pathResolver, RootManager rootManager)
    {
        _pathResolver = pathResolver;
        _rootManager = rootManager;
        Path = string.Empty;
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}
```

### Available Injectable Services

| Service | Purpose |
|---------|---------|
| `SubjectPathResolver` | Resolve subjects from paths |
| `RootManager` | Access root subject |
| `SubjectTypeRegistry` | Resolve types by name |
| `ConfigurableSubjectSerializer` | Serialize/deserialize subjects |
| `IHttpClientFactory` | HTTP client management |
| `ILogger<T>` | Logging |
| `IInterceptorSubjectContext` | Interceptor context for property tracking |
| `IEventBus` | Subscribe to the events of all subjects, see [Publishing Events](#publishing-events) |

### Referencing Other Subjects

Use paths to reference subjects in the object graph. See [Paths](../administration/paths.md) for full documentation.

**Quick Reference:**

| Prefix | Example |
|--------|---------|
| `/` (absolute) | `/Demo/Conveyor` |
| `./` (relative) | `./Child/Property` |
| `../` (parent) | `../Sibling/Property` |
| Brackets | `/Devices[0]` (for non-inlined collection indices) |

Use `SubjectPathResolver` to resolve paths in code. A subject that takes a path from its configuration calls `ResolveScopedSubject`, passes itself and resolves for each viewer with the permissions of that viewer, which its component has as `Permissions`:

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

`ResolveScopedSubject` and `ResolveScopedValue` are extension methods in `HomeBlaze.Services`. When the subject is on a markdown page, a relative path starts at the page and its first segment can be the name of a block on that page, as [Paths](../administration/paths.md) describes for page authors. When the subject is not on a page, they resolve relative to the subject, like `ResolveSubject` with the subject as the third argument. They return null unless the viewer may read every member the path reads through, and `ResolveScopedValue` also the property it ends at. `ResolveScopedValue` also gives null for a value that only pages can read, such as the `Value` of a [CalculatedValue](../administration/widgets/calculated-value.md), whose state metadata has `PublishesChanges = false`. A component that shows a value in its render uses `ResolveReadableProperty` instead, which finds it. A resolved subject is checked with `CanRead` before it is shown, as `ValueReader.ResolveSubject` does. Do not keep the result in a `[Derived]` or other public property: it is the same for every viewer, and page expressions and the MCP tools read it, so it would show a subject or value to a viewer who may not read it.

In a `[Derived]` getter, a resolution depends on what its path passes through: the property is computed again when a subject or property on the path changes, or when a target appears where the path stopped resolving, such as a property added at run time, but not when subjects are attached, moved or detached elsewhere in the graph, unless the search for a path meets a cycle, a subject outside the root or a property that is not intercepted, or an absolute path or a subject's path is resolved while no root is set, where it is computed again on every such change. A resolution in a component's render depends on `PathsVersion` instead, which changes on every such change. So does a `[Derived]` getter while its permissions refuse a member the path reads through, because what ends a refusal, such as other policies, may not be on the path. A refusal of only the property that `ResolveScopedValue` ends at adds no such dependency.

### Path Properties

`[SubjectPath]` on a `string` `[Configuration]` property makes the generated properties editor show a [`SubjectPathField`](#subjectpathfield-component), so that the path can be picked as well as typed. Without a type the path leads to a property, and with a type to a subject of that type, which can be an interface:

```csharp
[Configuration]
[SubjectPath]
public partial string? Path { get; set; }

[Configuration]
[SubjectPath(typeof(ValueMap))]
public partial string? Map { get; set; }
```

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

On a `[State]` property with a type, the property panel shows the subject at the path with a button that opens it. Use it to point at a subject elsewhere in the tree without attaching it, see [Shared Child Subjects](#shared-child-subjects):

```csharp
[State("Device")]
[SubjectPath(typeof(IInterceptorSubject))]
public partial string? DevicePath { get; internal set; }
```

### SubjectPathField Component

In an Edit component of your own, use the `SubjectPathField` component for a path. It provides a text input with a browse button that opens a tree picker dialog:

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
| `LocalSubjects` | `IDictionary<string, IInterceptorSubject>?` | `null` | The blocks of the page that the path is for. When set, also when empty, the picker offers values that only a page can read |
| `Class` | `string?` | `null` | CSS class for styling |
| `IsPropertyVisible` | `Func<RegisteredSubjectProperty, bool>?` | `null` | Which properties the picker shows |
| `CanSelectProperty` | `Func<RegisteredSubjectProperty, bool>?` | `null` | Which properties can be picked. An operation is listed only when this accepts it. Typed text is not checked |
| `CanSelectSubject` | `Func<IInterceptorSubject, bool>?` | `null` | Which subjects can be picked. Typed text is not checked |

---

### Page Layout Types

A type whose blocks only lay out a page, such as a card or a tab layout, is marked with `[PageLayout]`. Its blocks act on nothing and hold no secret, so an AI agent whose roles let it run Replace Text or Replace Content of a page may add, change, remove and move them, see [AI Agents](../administration/ai-agents.md#editing-page-layout). The attributes of its properties decide what such a block may hold:

- A `[SubjectPath]` with a subject type must lead to an existing subject.
- A `[LinkAddress]` may only hold a relative address or one with http, https or mailto.
- A block that sets a `[MediaAddress]`, such as the picture of a card, is no layout block.

```csharp
[PageLayout]
[InterceptorSubject]
public partial class Widget : ITitleProvider, IConfigurable
{
    [Configuration]
    [SubjectPath(typeof(IInterceptorSubject))]
    public partial string Path { get; set; }
}
```

Mark only types whose configuration is plain values and that do nothing but show content.

### Properties Shown on Pages

A `{{ path }}` expression on a page and a [value widget](../administration/widgets/basics.md#value-widgets) show the value of a property they reach only when the property is displayable: a partial (intercepted) property, a `[Derived]` property or a property with `[State]`, on the class or through an interface. They also show a value whose state metadata has `PublishesChanges = false`, which automations and virtual subjects do not find. An expression shows nothing and a value widget shows a dash for:

- A plain property, a public property without `[State]` that is no partial or `[Derived]` property. It is registered too but is no tracked value of the subject and can hold internal data, such as the text an agent is still writing. Mark a computed value that pages should show with `[Derived]`.
- A default property of an interface without `[State]`, such as `bool? IsDoorClosed => DoorState switch { ... }`, unless it is marked with `[Derived]`. It is no partial property of the class, so it counts as a plain property otherwise.
- A secret configuration property (`[Configuration(IsSecret = true)]`).
- A property marked with `[ExcludeFromExpressions]`, for a value that can hold secrets in another form, such as the raw source of a file.

A displayable property whose value type holds a secret configuration member, such as a record with a property marked `[Configuration(IsSecret = true)]`, renders as empty text, since the text of a record shows its members.

Every other configuration value of any subject is shown by design, also to an AI agent that reads a page with `ReadEvaluatedContent`, while the MCP tools themselves expose only state. Mark a value that must not appear on a page as secret.

```csharp
[ExcludeFromExpressions]
public partial string? Content { get; private set; }
```

### Publishing Events

A subject publishes events by implementing `IObservable<TEvent>` for each event type `TEvent` that implements `IEvent`. Events are discrete occurrences, such as a doorbell press, as opposed to state, which is a property. `IEventBus` relays the events of all subjects in the object graph, each with its source subject, and the Host system keeps the recent ones (see [Recent events](../administration/monitoring.md#recent-events)).

```csharp
public record DoorbellEvent : IEvent
{
    public required DateTimeOffset Timestamp { get; init; }
}

[InterceptorSubject]
public partial class Doorbell : IObservable<DoorbellEvent>
{
    private readonly Subject<DoorbellEvent> _events = new();

    public IDisposable Subscribe(IObserver<DoorbellEvent> observer) => _events.Subscribe(observer);

    private void OnPressed() => _events.OnNext(new DoorbellEvent { Timestamp = DateTimeOffset.UtcNow });
}
```

Event source rule: the bus calls `Subscribe` while the object graph is being changed, so `Subscribe` must not block, must not take a lock that the subject also holds while it changes the graph, and must not publish synchronously. An Rx `Subject<T>` meets this. See [Messages](../architecture/design/messages.md) for the bus and its contract.

---

## Building Subject Components

Subject components are Blazor components that visualize or edit subjects. There are three types:

| Component Type | Interface | Purpose | Example |
|----------------|-----------|---------|---------|
| Widget | `ISubjectComponent` | Compact display, dashboard cards | `MotorWidgetComponent` |
| Edit | `ISubjectEditComponent` | Configuration form | `MotorEditComponent` |
| Page | `ISubjectComponent` | Full page view | `MarkdownFilePageComponent` |

### Registration

Register components with the `[SubjectComponent]` attribute:

```csharp
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Motor))]
@implements ISubjectComponent

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private Motor? MotorSubject => Subject as Motor;
}
```

### One Instance per Subject

The host keys every subject component by its subject. When `Subject` changes to another subject instance, for example when the reader navigates from one page to another page of the same type or the subject is loaded again, the host disposes the component and creates a new one. `OnParametersSet` still runs when other parameters change for the same subject.

- **State per subject**: Keep the UI state of a subject, such as a pending send, the typed text, subscriptions and JavaScript listeners, in the component. It must not outlive a change of the subject, and the new instance starts without it.
- **Late work**: An awaited call can complete after the component was disposed, such as a chat reply that arrives after the reader moved on. Such a continuation must not touch the state of another subject, and it calls neither `StateHasChanged` nor JavaScript on a disposed component.

### Widget Components

Widgets are compact visual representations shown in dashboards and markdown pages:

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Motor))]
@inject IUserPermissions Permissions
@implements ISubjectComponent

@if (Subject is Motor motor)
{
    <MudPaper Class="pa-4" Elevation="2">
        <MudText Typo="Typo.h6">@(Permissions.Read(motor, static motor => motor.Name, "Motor"))</MudText>

        @if (Permissions.TryRead(motor, static motor => motor.CurrentSpeed, out var currentSpeed))
        {
            <MudText>Speed: @currentSpeed RPM</MudText>
        }

        @if (IsEditing && Permissions.TryRead(motor, static motor => motor.TargetSpeed, out var targetSpeed))
        {
            <!-- Inline editing when page is in edit mode -->
            <MudSlider T="int"
                       Class="edit-mode-interactive"
                       Value="@targetSpeed"
                       ValueChanged="@(speed => motor.TargetSpeed = speed)"
                       Min="0" Max="3000" />
        }
    </MudPaper>
}

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [CascadingParameter(Name = "IsEditing")]
    public bool IsEditing { get; set; }
}
```

`Permissions.Read` and `TryRead` show a value only to a viewer who may read it, see [Permissions](#permissions). The sample sets the property without checking the viewer to stay short; `MotorWidgetComponent` shows the check.

### IsEditing Cascading Parameter

When a page enters edit mode, an `IsEditing` cascading parameter is propagated to all child widgets. This enables inline editing behaviors:

```csharp
[CascadingParameter(Name = "IsEditing")]
public bool IsEditing { get; set; }
```

**Widget editing behaviors:**

| Approach | Description | Example |
|----------|-------------|---------|
| Inline editing | Show editable controls directly in widget | Slider for TargetSpeed |
| Ignore | Read-only widget, no editing support | Status displays |
| Hybrid | Simple fields inline, complex via dialog | Basic fields inline, advanced via dialog |

The page next to the text editor of the Split mode gets `IsEditing` false. Its content is `inert`, so that neither the pointer nor the keyboard reaches a control, and a widget needs nothing to keep the preview from writing the page under the unsaved text of the editor.

### Auto Edit Button

In the Inline mode of a page, a click on a widget selects it, and the host shows a bar with its actions above the top right corner of the widget: select the parent, move up and down, add to its slots with "+", edit and delete. Edit is there when the widget has an Edit component or configuration properties, so a widget without either, such as a `ValueList`, gets no edit button. A double click opens the same edit dialog. The blocks of text of a markdown page are selectable as well and are edited in a Markdown dialog. In the Split mode, the page next to the editor cannot be operated.

- Clicking it opens the `SubjectEditDialog` with the Edit component, or with the generated properties editor without one
- A widget inside another one has an arrow up button that selects the widget around it, and Escape or a click on the page clears the selection
- The content of a widget takes no mouse input while the page is edited, so that a click selects the widget instead of operating it. A part that is meant to be used while the page is edited takes it back with the class `edit-mode-interactive`, as the slider above does, or with `edit-mode-selected-interactive` once its widget is selected
- No boilerplate needed in widget components

### Editor Support

Most widgets need nothing for the editing of a page. The host selects them, shows their bar, moves, adds and deletes their blocks, and opens their edit dialog. Each `[Slot]` gets its entries in the "+" menu, and content that a widget renders with `SubjectComponent`, as [Rendering Slots](#rendering-slots) shows, gets insert lines and selectable blocks of text. The Split preview is `inert` and needs no handling either.

Three cases ask for a few lines:

| Case | What to do | Example |
|------|------------|---------|
| The widget shows nothing on a viewed page | Render a `WidgetChip` while the page is edited inline, so that the widget has an area to click | `ValueMapWidget`, `CalculatedValueWidget`, a `Responsive` whose content the screen hides |
| Parts of the widget become blocks of their own once it is selected | Derive from `SelectionContainingWidgetBase` and render those parts only while `ContainsSelection` is true | The rows of a `ValueList`, the cases of a `ValueMap` |
| The widget has controls that act, such as a button or a switch | Disable them while `IsEditing` is true. The host takes the pointer from the content of a widget while the page is edited, but the keyboard still reaches a control | `DoorLockWidget` |

### Permissions

The person who views a page may not be allowed to do everything a widget offers. `IUserPermissions` from the package `HomeBlaze.Authorization.Abstractions`, injected per circuit, answers what they may do with a registered member: `CanRead`, `CanWrite` and `CanInvoke`, each false as well when they may not read the member or its subject, as every action needs read, except a secret, which an administrator writes when its subject can be reached. `CanRead` of a subject answers whether they see it at all. It raises `Changed` when the answers may have changed, such as after a role change. Without sign-in configured, the user may do nothing. A widget injects it with `@inject IUserPermissions Permissions` and needs no base class: `SubjectComponent`, which hosts every widget, renders it again on `Changed`. A component outside a widget host, such as a menu, derives from `PermissionsComponentBase` from `HomeBlaze.Components.Abstractions`, which renders it again on `Changed`; override `OnPermissionsChanged` to react otherwise, and call the base to keep rendering.

A widget shows every member of a subject only when the viewer may read it, through the read methods of `IUserPermissions` in `UserPermissionsReadExtensions`. Without a subject, they answer as for a hidden property:

| Method | Gives |
|--------|-------|
| `Permissions.Read(device, static device => device.Title, "Device")` | The value, or the fallback when the roles hide the property, its subject, or a subject that is the value |
| `Permissions.TryRead(device, static device => device.IsConnected, out var isConnected)` | False when the roles hide the value, so that a hidden value differs from a null one |
| `Permissions.ReadSubjects(device, static device => device.Pins)` | The child subjects of a collection or dictionary that the roles do not hide, empty when they hide the property |
| `Permissions.TryReadSubjects(device, static device => device.Pins, out var pins)` | False when the roles hide the property, so that a hidden collection differs from an empty one |

The getter is a lambda that reads one property of its parameter, such as `static device => device.Title`. The name of the property comes from its source text, which the compiler passes, so a getter written in any other form, such as a chain, a method call or a captured variable, throws an `ArgumentException`; never pass the text by hand. The getter runs only after the check. A single subject that is the value is also checked for being readable. A collection of subjects, also one typed as an interface that subjects implement such as `IPowerMeter[]`, goes through `ReadSubjects`, which checks each one and leaves out an item that is not a subject. `Read` throws for a collection of a type that derives from `IInterceptorSubject` and does not check the items of any other. A test scans the compiled code of every widget of HomeBlaze and fails on a read of a subject outside such a getter, on a getter that reads another property than its text names, and on a collection of subjects read with `Read` or `TryRead` (`WidgetReadGuardTests` in `HomeBlaze.Host.Tests`). A value must never look like another one because it is hidden:

- **A value that can be missing** renders as missing, such as with a dash, when the roles hide it. Anything else is left out, such as the chip of a connection state, a count or a progress bar, which would otherwise show false or zero.
- **What follows from a value** follows the checked value as well: icons, colors, texts, conditions and tooltips. The icon of an unknown lock state, for example, is neither a locked nor an unlocked lock.
- **A control that shows a current value**, such as a switch or a slider, is left out when the roles hide the value, as it would show off or zero. `Permissions.CanRead(subject, propertyName)` answers whether the viewer is shown a property without its value, which is false as well when the viewer may not read the subject. A control that shows none, such as a button, only needs the check of its operation.

`TeslaVehicleWidget`, `SonosPlayerWidget` and `LuxtronikHeatPumpWidget` are examples. Test a widget with a viewer who may not read one member, as their access tests do with `WidgetAccessTestBase`.

A widget runs an operation of its subject by name through `OperationInvoker.InvokeAsync(..., subject, methodName, arguments, ...)` from `HomeBlaze.Components`, never by calling the method itself. It checks `CanInvoke` right before the method starts, shows a refusal, such as when the roles changed after the control rendered, in the message box titled `AccessDeniedTexts.Title`, and a failure in the error dialog, and never throws for a failing method. Disable a control the user may not use with the tooltip `AccessDeniedTexts.Tooltip` from `HomeBlaze.Components.Abstractions`:

```razor
@inject IUserPermissions Permissions
@inject IServiceProvider ServiceProvider
@inject IDialogService DialogService

@{
    var canStop = MotorSubject is { } motor && Permissions.CanInvoke(motor, nameof(Motor.StopAsync));
}
<MudButton Disabled="@(!canStop)" title="@(canStop ? null : AccessDeniedTexts.Tooltip)" OnClick="StopAsync">Stop</MudButton>

@code {
    private Task StopAsync() =>
        OperationInvoker.InvokeAsync(DialogService, ServiceProvider, Permissions, MotorSubject!, nameof(Motor.StopAsync), null, CancellationToken.None);
}
```

The arguments are the parameters of the method that require input, in their order, so `SetSpeedAsync(int speed, CancellationToken cancellationToken)` takes `[speed]`. A component that handles the outcome itself, without these dialogs, calls `TryInvokeAsync` of `UserPermissionsExtensions` from `HomeBlaze.Authorization.Abstractions`, which makes the same check and returns `PermittedOperationOutcome.Denied` on a refusal. A widget that sets a property checks `CanWrite` for its registered member before it writes, and writes through `PropertyWriter` from `HomeBlaze.Components.Controls`, which persists a changed `[Configuration]` property through its owner. The controls of a page write this way. What a method writes itself is not checked again.

A query that shows values of other members to its caller, as `ReadEvaluatedContent` of a page does, takes `[FromServices] IUserPermissions` and leaves out what they do not allow to read. The caller passes its own: the circuit of a person, and for an agent or an MCP client the permissions of its access policy. An operation that checks what its caller may do takes them the same way, such as `ReplaceContent`, which refuses without `CanInvoke` on its own member and `CanRead` on the `Content` of its page; through MCP an operation gets permissions that read only what the tools list, except the `Content` of the page whose operation runs, write no member, administer nothing, and forward `CanWriteMetadata`, `CanInvoke` and that read to the permissions of the agent or MCP client, see [Security Design](../architecture/design/security.md#enforcement). Without a registered `IUserPermissions` the default registration denies everything, so treat a missing one as deny-all.

A widget that shows nothing, with a chip while it is edited inline. `Selection` is only set while the page is edited inline, never in the Split preview:

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Schedule))]
@implements ISubjectComponent

@if (IsEditing && Selection is not null)
{
    <WidgetChip Icon="@Icons.Material.Filled.Schedule" Text="Schedule" />
}

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [CascadingParameter(Name = "IsEditing")]
    public bool IsEditing { get; set; }

    [CascadingParameter]
    public WidgetSelection? Selection { get; set; }
}
```

`SelectionContainingWidgetBase` provides `IsEditing`, `Selection` and `ContainsSelection`, and renders the widget again only when the selection enters or leaves it. A widget that overrides `OnParametersSet` calls the base first:

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Schedule))]
@implements ISubjectComponent
@inherits SelectionContainingWidgetBase

@if (IsEditing && Selection is not null)
{
    <WidgetChip Icon="@Icons.Material.Filled.Schedule" Text="Schedule" />

    @if (ContainsSelection && Subject is Schedule schedule)
    {
        @foreach (var entry in schedule.Entries)
        {
            <SubjectComponent Subject="@entry" Type="SubjectComponentType.Widget" />
        }
    }
}

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }
}
```

### Content Slots

A widget type can take content from the markdown page it is used on: text, expressions and other widgets. The type declares where the content goes with `[Slot]` on properties, and the page fills these properties from the content of the block. The attribute is in `HomeBlaze.Abstractions.Attributes`.

[Markdown Pages](../administration/pages.md) is the guide for the page side: the colon lines that open and end a block, the arguments and what a page author sees when something is wrong. [Widgets](../administration/widgets/overview.md) is the reference of the widgets that ship, and [Page Errors](../administration/page-errors.md) lists the messages. This section is the side of the widget author. Its samples of page source use the names of that guide: a block starts with a head line of colons and a name, a block whose name has no dot is a slot block, and a closing line is written only where the next head line does not end the block.

#### Declaring Slots

The type of the property decides what a block produces, and the name of the slot decides what a block is called on the page.

| Declaration | Blocks on the page | Value of the property |
|-------------|--------------------|-----------------------|
| `[Slot(IsDefault = true)] IInterceptorSubject? Content` | Everything in the widget block that is not a slot block | The content, or `null` when there is none |
| `[Slot] IInterceptorSubject? Footer` | One `Footer` block | The content of that block, or `null` without a block |
| `[Slot("Item")] IInterceptorSubject[] Items` | Any number of `Item` blocks | One content value per block, in page order |
| `[Slot] Sidebar? Sidebar` | One `Sidebar` block with arguments | One `Sidebar` that the page created, or `null` without a block |
| `[Slot("Tab")] Tab[] Tabs` | Any number of `Tab` blocks with arguments | One `Tab` per block, in page order |

**The default slot.** `IsDefault = true` makes a slot the place for everything in the widget block that is not a slot block. `Card` declares its body this way:

```csharp
[Slot(IsDefault = true)]
public partial IInterceptorSubject? Content { get; set; }
```

~~~~markdown
:: HomeBlaze.Components.Card Title="Conveyor Belt"
This text, the expression {{ ../Conveyor/CurrentSpeed }} and the widget below are the value of `Content`.

::: HomeBlaze.Components.Widget Path=../Conveyor
:::
::
~~~~

**A named slot.** Without a name in the attribute, the slot has the name of the property. `Card` declares its footer this way, and the page fills it with a `Footer` block:

```csharp
[Slot]
public partial IInterceptorSubject? Footer { get; set; }
```

~~~~markdown
:: HomeBlaze.Components.Card Title="Conveyor Belt"
The body of the card.

::: Footer
This text is the value of `Footer`.
:::
::
~~~~

**A block name that differs from the property name, and a list of content.** The name in the attribute is what one block is called on the page. An array takes one value per block, so the property has a plural name and the block the singular. `FlowLayout` declares its cells this way:

```csharp
[Slot("Item")]
public partial IInterceptorSubject[] Items { get; set; }
```

~~~~markdown
:: HomeBlaze.Components.FlowLayout
::: Item
The first value of `Items`.
:::
::: Item
The second value of `Items`.
:::
::
~~~~

**A list of typed values.** When the type of the slot is a subject class of your own, the page creates one instance of that class per block. The arguments of the block set the `[Configuration]` properties of the instance, the block can have a `#name`, and the content of the block goes to the default slot of the instance. `TabLayout` gets its tabs this way, and `Tab` is the class of one tab (both shortened):

```csharp
[InterceptorSubject]
public partial class TabLayout : IConfigurable, ITitleProvider
{
    public TabLayout()
    {
        Tabs = [];
    }

    [Slot("Tab")]
    public partial Tab[] Tabs { get; set; }

    public string? Title => null;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

[InterceptorSubject]
public partial class Tab : IConfigurable
{
    [Configuration]
    public partial string? Title { get; set; }

    [Configuration]
    public partial string? Icon { get; set; }

    [Slot(IsDefault = true)]
    public partial IInterceptorSubject? Content { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
```

~~~~markdown
:: HomeBlaze.Components.TabLayout
::: Tab#cooling Title="Cooling Fan" Icon=AcUnit
The value of `Content` of the first `Tab`.
:::
::: Tab#exhaust Title="Exhaust Fan"
The value of `Content` of the second `Tab`.
:::
::
~~~~

**A single typed value.** The same without an array: one block creates one instance. None of the widgets that ship has such a slot. The `SidebarLayout` of ["A Complete Widget"](#a-complete-widget) below declares one:

```csharp
[Slot]
public partial Sidebar? Sidebar { get; set; }
```

~~~~markdown
:: MyCompany.Widgets.SidebarLayout
::: Sidebar#menu Width=200
The value of `Content` of the `Sidebar`.
:::

The value of `Content` of the layout.
::
~~~~

What a page author cannot do with each kind:

- **Content slots take no arguments**: A block for a slot of the type `IInterceptorSubject` takes no arguments, no `#name` and no `json` block. The page shows an error for them.
- **Typed slots are configured like widget blocks**: A block for a slot with a class of your own takes the `[Configuration]` properties of that class as arguments and in a `json` block, with the same checks as a widget block.
- **One block for a single value**: A second block for a slot that is no array is an error on the page.

**An editor for a list of typed values.** To add or remove a value, the editor of a widget replaces the array with a new one and saves the owner, as the editors of `GridLayout` and `CanvasLayout` do with `RootManager.WriteConfigurationOrWarnAsync`. To change a value, it saves that value, which writes the head line and the `json` block of its block. A new value is written as a block after the last block of the slot, as [Editing in the Page Editor](../administration/pages.md#editing-in-the-page-editor) describes for cells and nodes. The order of the values is never written, because the text decides it: a save with the values in another order than their blocks is refused, and so is a save with one value twice.

#### Rules for a Slot Property

A slot property must meet these rules. A declaration that breaks one cannot be used: every block of that type then shows an error box with the message of the table, with the short type name and a colon before it, like "Gauge: the slot 'Content' needs a setter." No instance is created.

| Rule | Message when it is broken |
|------|---------------------------|
| The property is a `partial` property of an `[InterceptorSubject]` class. The page writes through the intercepted property, which is what attaches the content to the object graph | `the slot 'Content' must be a partial property of a subject class.` |
| The property has a setter | `the slot 'Content' needs a setter.` |
| The type is `IInterceptorSubject`, a subject class, or an array of one of them | `the slot 'Content' must hold subjects.` |
| A subject class as slot type can be created, so it is no interface and no abstract class | `the type GaugeBase of the slot 'Scale' cannot be created because it is abstract or an interface.` |
| The slot name is not empty | `the slot of the property 'Content' needs a name.` |
| The slot name contains no dot, because a name with a dot is a type name on a page | `the slot name 'My.Slot' must not contain a dot.` |
| The slot name can be written as the name of a slot block: it starts with a letter or `_` and has only letters, digits and `_` | `the slot name 'My-Item' cannot be written on a page. A slot name starts with a letter or '_' and has only letters, digits and '_'.` |
| Each slot name is declared once per type | `the slot 'Content' is declared twice.` |
| A type has at most one default slot | `there is more than one default slot.` |
| The default slot has the type `IInterceptorSubject` and is no array | `the default slot 'Content' must be of type IInterceptorSubject.` |

More that a declaration should follow:

- **Name**: The slot name defaults to the property name and is case-sensitive. For an array, set the singular explicitly, like `[Slot("Item")]` on `Items`.
- **Arrays**: Initialize an array property with an empty array in the constructor. All values of one slot have the same type. Mixed types in one list slot are not supported.
- **The class of a typed slot**: It must implement `IConfigurable` and be known to HomeBlaze like every subject type. Otherwise the page shows "The type 'MyCompany.Widgets.Sidebar' of the slot 'Sidebar' could not be created. It must be a registered configurable subject type." Give it a default slot of its own when its blocks should take content. Put `[ExcludeFromCreation]` on it, because it only exists inside its widget and the create dialog would offer it on its own otherwise, see [Hiding a Type](#hiding-a-type).
- **Not configuration on a page**: A slot property is not configuration on a page. Its values live in the text of the page as blocks, and an argument or a name in the `json` block that sets it is an error on the page that says how the slot is filled. Only an empty list of a slot that takes several blocks is ignored in the `json` block, because earlier versions wrote one for every layout. Put `[Configuration]` on it as well only when the same property must also be read and written in a configuration file, as `GridLayout.Cells` does.

#### Rendering Slots

A widget component renders a slot with `SubjectComponent` and does not need to know what the content is. The value of a content slot is a subject that stands for the content of the block. Treat it as opaque and render it.

**One slot.** `CardWidget.razor` renders the body and the footer of a card (shortened):

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Card))]
@implements ISubjectComponent

<MudPaper Class="pa-4 card-widget" Elevation="2">
    <MudText Typo="Typo.h6">@CardSubject?.Title</MudText>

    <SubjectComponent Subject="@CardSubject?.Content" Type="SubjectComponentType.Widget" />

    @if (CardSubject?.Footer is not null)
    {
        <MudDivider Class="my-2" />
        <SubjectComponent Subject="@CardSubject.Footer" Type="SubjectComponentType.Widget" />
    }
</MudPaper>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private Card? CardSubject => Subject as Card;
}
```

**A list slot.** `FlowLayoutWidget.razor` renders one cell per value of `Items` (shortened):

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(FlowLayout))]
@implements ISubjectComponent

<div class="flow-layout" style="display: grid; gap: 16px;">
    @foreach (var item in Flow?.Items ?? [])
    {
        <div class="flow-layout-item">
            <SubjectComponent Subject="@item" Type="SubjectComponentType.Widget" />
        </div>
    }
</div>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private FlowLayout? Flow => Subject as FlowLayout;
}
```

**Typed slot values.** `TabLayoutWidget.razor` reads the configuration of each `Tab` and renders its content (shortened):

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(TabLayout))]
@implements ISubjectComponent

@{
    // Read once per render and never kept: a reload assigns a new array.
    var tabs = Layout?.Tabs ?? [];
}

<MudTabs>
    @foreach (var tab in tabs)
    {
        <MudTabPanel Text="@tab.Title">
            <SubjectComponent @key="tab" Subject="@tab.Content" Type="SubjectComponentType.Widget" />
        </MudTabPanel>
    }
</MudTabs>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private TabLayout? Layout => Subject as TabLayout;
}
```

Rules for rendering:

- **`null` renders nothing**: `SubjectComponent` with a slot that is `null` renders nothing. Test for `null` only when the widget shows something around the slot, like the divider of the card. A slot block without content gives a value that is not `null` and renders nothing.
- **Read in the render, keep nothing**: Read slot properties inside the render and do not keep their values in fields. Each component renders again when a property changes that its own render read, wherever and whenever it renders, and a change of the page text assigns new values and new arrays.
- **Not in lifecycle methods**: A value read in `OnInitialized`, `OnParametersSet`, after an `await` or in an event handler is not tracked, because a change renders the component again without running these methods. Read values that the markup shows in the render.
- **Identity of typed values**: A typed value whose block has a `#name` stays the same instance when the page text changes, so a component can compare instances to keep its state. `TabLayoutWidget.razor` keeps the selected tab this way and compares it with the tabs of the current render only.

#### A Subject on a Page: Identity and Lifecycle

What a widget author must know about the life of a subject that a page creates. It holds for the subject of a widget block and for a typed slot value alike.

- **`IConfigurable` is required**: A type that a page uses as a block must implement `IConfigurable`, also when it has no configuration, like `ValueList`. For a type without it, the page shows an error that says the type cannot be used as a block.
- **Names of the configuration**: A page names a `[Configuration]` property by its property name, for example `TargetSpeed=1200` on the head line and `"TargetSpeed"` in the `json` block, also for the properties of nested objects and subjects. Configuration files keep camelCase, and a page uses the property names. An explicit JSON name on a property, such as `[JsonPropertyName]`, applies to configuration files only.
- **Creation**: The page creates the subject through the service provider, so constructor injection works, then sets the `[Configuration]` properties that the block names and then fills the slots. It does not call `ApplyConfigurationAsync` for a new subject.
- **Kept across reloads**: The page is read again with every change of its text. While the block stays, the page keeps the instance and updates it in place: it sets every `[Configuration]` property that the block names again, also when the value did not change, calls `ApplyConfigurationAsync`, and assigns the slots again. Expect all of this to run often.
- **A new instance**: The page creates a new instance when the name, the position or the type of the block changes, when an argument is removed from the block, and when the block around it gets a new instance. The section "What an Edit of the Page Keeps" of [Markdown Pages](../administration/pages.md#what-an-edit-of-the-page-keeps) has the rules as a page author sees them.
- **Slot values**: A content slot keeps its value while its block stays, and a list slot gets a new array on every reload. A slot whose block was removed is set to `null`, or to an empty array.
- **Subjects in the configuration**: A subject that the `json` block holds as a value of a `[Configuration]` property is created again on every reload, because the configuration is applied again. A property that is a slot as well, like the `Child` of a grid cell, is filled from the content of its block and follows the rule for slot values.
- **Release after an error**: The subject of a block that ends as an error box is released again. This also holds for the typed slot values and nested subjects that were created for it. A hosted subject can therefore get `StopAsync` without a preceding `StartAsync`.
- **Failures are shown**: An exception from the constructor, from a property setter or from `ApplyConfigurationAsync` does not take the page down. The block shows an error box with the message of the exception, and the log has the stack trace.
- **Never wait for the own page**: A subject must not wait for a write or a reload of its own page from its constructor, from a property setter or from `ApplyConfigurationAsync`. The reloads of one page run one after the other, so such a wait would never end.
- **Paths**: A subject that resolves a path from its configuration should call `ResolveScopedSubject` or `ResolveScopedValue`, so that the path starts at the page and can use the names of blocks. See "Referencing Other Subjects" above.

#### A Complete Widget

A layout that shows page content next to a sidebar, from the subject to the component to the page. The sidebar is a typed slot value with a width, and the main content is the default slot.

The subjects, in a subject project as [Project Structure](#project-structure) describes it:

```csharp
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace MyCompany.Widgets;

/// <summary>
/// The sidebar of a <see cref="SidebarLayout"/>.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class Sidebar : IConfigurable
{
    public Sidebar()
    {
        Width = 240;
    }

    /// <summary>
    /// The width of the sidebar in pixels.
    /// </summary>
    [Configuration]
    public partial int Width { get; set; }

    /// <summary>
    /// What the sidebar shows.
    /// </summary>
    [Slot(IsDefault = true)]
    public partial IInterceptorSubject? Content { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>
/// Shows page content next to a sidebar.
/// </summary>
[Category("Dashboard")]
[Description("Shows page content next to a sidebar")]
[InterceptorSubject]
public partial class SidebarLayout : IConfigurable
{
    /// <summary>
    /// The main content.
    /// </summary>
    [Slot(IsDefault = true)]
    public partial IInterceptorSubject? Content { get; set; }

    /// <summary>
    /// The sidebar, created from the <c>Sidebar</c> block.
    /// </summary>
    [Slot]
    public partial Sidebar? Sidebar { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
```

The widget component, in the UI project next to it. `SubjectComponent` is in `HomeBlaze.Components`:

```razor
@using HomeBlaze.Components
@using HomeBlaze.Components.Abstractions
@using HomeBlaze.Components.Abstractions.Attributes
@using Namotion.Interceptor

@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(SidebarLayout))]
@implements ISubjectComponent

@{
    // Read once per render and never kept: a reload can assign another sidebar.
    var sidebar = Layout?.Sidebar;
}

<div style="display: flex; gap: 16px;">
    @if (sidebar is not null)
    {
        <div style="flex: 0 0 @(sidebar.Width)px; min-width: 0;">
            <SubjectComponent Subject="@sidebar.Content" Type="SubjectComponentType.Widget" />
        </div>
    }

    <div style="flex: 1; min-width: 0;">
        <SubjectComponent Subject="@Layout?.Content" Type="SubjectComponentType.Widget" />
    </div>
</div>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private SidebarLayout? Layout => Subject as SidebarLayout;
}
```

A page that uses it:

~~~~markdown
:: MyCompany.Widgets.SidebarLayout#factory
::: Sidebar#menu Width=200
**Motors**

The conveyor runs at {{ ../Conveyor/CurrentSpeed }} RPM.
:::

::: HomeBlaze.Components.Card Title="Conveyor Belt"
:::: HomeBlaze.Components.Widget Path=../Conveyor
::::
:::
::
~~~~

The page author sees the sidebar with a width of 200 pixels at the left and the card at its right. `Width=200` sets `Sidebar.Width`, the text in the `Sidebar` block is `Sidebar.Content`, and the card is `SidebarLayout.Content`.

### Edit Components

Edit components provide configuration forms. The Edit button and the save of an Edit component require that the person may administer every `[Configuration]` property of the subject, so a subject without any has no Edit button, unless the component saves through an [edit operation](#operations):

```razor
@attribute [SubjectComponent(SubjectComponentType.Edit, typeof(Motor))]
@implements ISubjectEditComponent

<MudTextField @bind-Value="_name"
              @bind-Value:after="OnFieldChanged"
              Label="Name"
              Required="true"
              Immediate="true" />

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [Parameter]
    public bool IsCreating { get; set; }

    private Motor? MotorSubject => Subject as Motor;

    private string _name = string.Empty;
    private string _originalName = string.Empty;

    public bool IsValid => !string.IsNullOrWhiteSpace(_name);
    public bool IsDirty => _name != _originalName;

    public event Action<bool>? IsValidChanged;
    public event Action<bool>? IsDirtyChanged;

    protected override void OnInitialized()
    {
        _name = MotorSubject?.Name ?? string.Empty;
        _originalName = _name;
    }

    private void OnFieldChanged()
    {
        IsValidChanged?.Invoke(IsValid);
        IsDirtyChanged?.Invoke(IsDirty);
    }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        if (MotorSubject != null && IsValid)
        {
            MotorSubject.Name = _name;
            _originalName = _name;
            IsDirtyChanged?.Invoke(false);
        }

        return Task.CompletedTask;
    }
}
```

**ISubjectEditComponent contract:**

| Member | Purpose |
|--------|---------|
| `IsValid` | Can the form be saved? |
| `IsDirty` | Have changes been made? |
| `IsValidChanged` | Event fired when validity changes |
| `IsDirtyChanged` | Event fired when dirty state changes |
| `IsCreating` | Set by the hosting panel: `true` while the subject is being created, `false` while it is edited |
| `SaveAsync` | Persist changes |

A component raises `IsValidChanged` whenever `IsValid` changes. The remarks on `ISubjectEditComponent.IsValidChanged` describe what the dialogs and the page editor do with it. The handler of `@bind-Value:after` runs each time the bound value is committed, whichever way it changed (typing, pasting, autofill), which a key handler such as `OnKeyUp` does not cover. A text field commits its value when it loses focus, and with `Immediate="true"` on every keystroke.

### Edit Component Lifecycle: OnInitialized vs OnParametersSet

**CRITICAL:** Edit components must use `OnInitialized()` or `OnInitializedAsync()`, **NOT** `OnParametersSet()` or `OnParametersSetAsync()`.

**Why?**

`OnParametersSet()` is called **multiple times** whenever any parameter changes, which causes:
- **Loss of user edits**: Form field values are reset to the Subject's current values
- **Broken dirty tracking**: `_original*` values are reset, breaking `IsDirty` logic
- **Poor UX**: Users lose their work mid-edit

**Correct pattern with local state and dirty tracking:**

```razor
@attribute [SubjectComponent(SubjectComponentType.Edit, typeof(Motor))]
@implements ISubjectEditComponent

<MudForm>
    <MudTextField @bind-Value="_name"
                  @bind-Value:after="OnFieldChanged"
                  Label="Name"
                  Required="true"
                  Immediate="true" />

    <MudNumericField @bind-Value="_targetSpeed"
                     @bind-Value:after="OnFieldChanged"
                     Label="Target Speed (RPM)"
                     Min="0" Max="10000"
                     Class="mt-4" />
</MudForm>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [Parameter]
    public bool IsCreating { get; set; }

    private Motor? MotorSubject => Subject as Motor;

    // Local backing fields for form inputs
    private string _name = string.Empty;
    private int _targetSpeed;

    // Original values for dirty tracking
    private string _originalName = string.Empty;
    private int _originalTargetSpeed;

    public bool IsValid => !string.IsNullOrWhiteSpace(_name);
    public bool IsDirty => _name != _originalName ||
                           _targetSpeed != _originalTargetSpeed;

    public event Action<bool>? IsValidChanged;
    public event Action<bool>? IsDirtyChanged;

    // ✓ CORRECT: Use OnInitialized - runs once when component is created
    protected override void OnInitialized()
    {
        if (MotorSubject != null)
        {
            // Load values from subject into local fields
            _name = MotorSubject.Name;
            _targetSpeed = MotorSubject.TargetSpeed;

            // Store originals for dirty tracking
            _originalName = _name;
            _originalTargetSpeed = _targetSpeed;
        }
    }

    private void OnFieldChanged()
    {
        IsValidChanged?.Invoke(IsValid);
        IsDirtyChanged?.Invoke(IsDirty);
    }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        if (MotorSubject != null && IsValid)
        {
            // Apply local values back to subject
            MotorSubject.Name = _name;
            MotorSubject.TargetSpeed = _targetSpeed;

            // Update originals after save
            _originalName = _name;
            _originalTargetSpeed = _targetSpeed;

            IsDirtyChanged?.Invoke(false);
        }

        return Task.CompletedTask;
    }
}
```

**For async initialization (e.g., file loading):**

```razor
@implements ISubjectEditComponent

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private JsonFile? File => Subject as JsonFile;
    private string _originalContent = string.Empty;
    private string _currentContent = string.Empty;

    public bool IsDirty => _currentContent != _originalContent;

    // ✓ CORRECT: Use OnInitializedAsync for async operations
    protected override async Task OnInitializedAsync()
    {
        if (File != null)
        {
            await using var stream = await File.ReadAsync(CancellationToken.None);
            using var reader = new StreamReader(stream);
            _originalContent = await reader.ReadToEndAsync();
            _currentContent = _originalContent;
        }
    }
}
```

**Why OnInitialized works:**

Edit components are **recreated** when editing different subjects. The component lifetime matches the editing session:
- Opening edit dialog → component created → `OnInitialized` runs once
- Editing in dialog → component stays alive, parameters don't change
- Closing/saving → component disposed
- Opening different subject → **new component instance** → `OnInitialized` runs for new subject

**Common mistake to avoid:**

```razor
// ✗ WRONG: Don't use OnParametersSet
protected override void OnParametersSet()
{
    if (MotorSubject != null)
    {
        _name = MotorSubject.Name;         // Overwrites user edits!
        _originalName = _name;              // Resets dirty tracking!
    }
}
```

This pattern applies to:
- **Edit components** (opened via SubjectEditDialog)
- **The create dialog** (SubjectSetupDialog hosts the same edit components with `IsCreating = true`)
- **Widget components** (if they use local state for inline editing)
- **Configuration editors** (ConfigurationPropertiesEditor pattern)

### Page Components

Page components provide full-page views:

```razor
@attribute [SubjectComponent(SubjectComponentType.Page, typeof(MarkdownFile))]
@implements ISubjectComponent

<CascadingValue Value="@_isEditing" Name="IsEditing">
    <div class="markdown-content">
        @foreach (var widget in GetWidgets())
        {
            <SubjectComponent Subject="@widget" Type="SubjectComponentType.Widget" />
        }
    </div>
</CascadingValue>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private bool _isEditing = false;

    private void ToggleEditMode()
    {
        _isEditing = !_isEditing;
    }
}
```

### Summary

| Feature | Widget | Edit | Page |
|---------|--------|------|------|
| Shows subject data | Yes | Yes | Yes |
| Compact/card format | Yes | No | No |
| Full configuration | No | Yes | No |
| Uses IsEditing | Yes (optional) | No | Yes (provides) |
| Auto edit button | Yes (if Edit component or configuration properties) | N/A | No |
