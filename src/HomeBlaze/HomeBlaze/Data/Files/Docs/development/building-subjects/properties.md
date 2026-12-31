---
title: Properties
navTitle: Properties
---

# Properties

How a subject declares its settings and readings, and how the property panel orders them. Part of [Building Custom Subjects](../building-subjects.md).

## Configuration Properties

Properties marked with `[Configuration]` are persisted to JSON, in a subject that implements [`IConfigurable`](paths-and-services.md#configuration-lifecycle):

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
- Are **persisted** to `Secrets.json` in the data folder; the file in `Files/` holds a `$secret:` reference instead (see [Configuration](../../administration/configuration.md#data-folder))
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
| `IsHistorized` | Whether history records the property, `true` by default, see [History](../../architecture/design/history.md#recording) | `false` for a noisy diagnostic value |

A `[State]` property of a type other than a number, `bool`, `string` or enum is recorded only when its type is marked `[Historizable]`, see [Recording](../../architecture/design/history.md#recording) for the stored shape and its rules.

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

The subject keeps the value from decreasing: if the API reports periodic buckets (daily, monthly) that reset, the subject accumulates them into a true counter and persists the offset via `[Configuration]`. Only a reset of the device or service that owns the counter (for example a reboot that clears it) may restart the value at 0 or step it back once. A consumer that computes deltas, such as the history `Delta` aggregation, counts a drop below half of the previous value as a restart from 0 and a smaller drop as no change. It skips `null` and steps from the last value before it to the first one after it, because the counter keeps counting while its source is offline, so a change of the counter's source to one with another value counts as one such step; see [Query semantics](../../architecture/design/history.md#query-semantics).

### Readings Are Null Until Observed

A property that holds a reading of a device or a service, such as a temperature, a power or the state of a door, is nullable and `null` until the subject received the value from its source. A subject must not restore readings at startup from a cache, a file or the history, and should set a reading back to `null` when it knows that its source is offline. [Automations](../../administration/automation.md#unknown-values) and page expressions treat `null` as unknown, so a rule over a reading waits after a restart until the device reports. Where values can get stale, implementing `ILastUpdatedProvider` is recommended, so that a rule can check their age, as in `now - /Devices/Meter/LastUpdated < 1m`.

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
- Computes a value; it never forwards a value of another subject or renames a live value, see [Modeling Subjects](modeling.md#modeling-subjects)
- Automatically recalculates when `TargetSpeed` or `CurrentSpeed` changes
- Reads another subject through intercepted properties or through a field that holds its owner (see [Shared Child Subjects](modeling.md#shared-child-subjects)). Through a field that holds any other subject, it stops following that subject once the subject is detached and attached again while this one stays attached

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

`KnownAttributes.Minimum` and `KnownAttributes.Maximum` give a number property its range, declared as above. A widget that shows or sets a number within a range reads them when the page sets no range of its own, and only when their value is a number and the viewer may read them; [Ranges](../../administration/widgets/basics.md#ranges) has the order in which the widget looks for each end, including the range 0 to 1 of a property with `StateUnit.Percent`. Like `KnownAttributes.IsEnabled` and unlike `State` and `Configuration`, they have no `HomeBlaze:` prefix: they describe the value and not how HomeBlaze shows it, so they read naturally where a connector exports the property, and an external source can provide them under the same name.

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
