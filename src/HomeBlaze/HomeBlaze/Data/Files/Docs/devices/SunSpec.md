---
title: SunSpec Devices
icon: SolarPower
---

# SunSpec Devices

Reads inverters, meters and batteries that implement the [SunSpec](https://sunspec.org) Modbus information models, over Modbus TCP. This integration is read only: it only sends read requests.

## How It Works

A SunSpec device describes itself with a chain of models after the "SunS" marker at register 40000, 50000 or 0. On every connect HomeBlaze walks this chain for each configured unit ID and shows what it finds:

- **Units**: one entry per unit ID. A meter or battery can sit behind the same connection under another unit ID.
- **Logical devices**: each Common model (model 1) starts a new device, so an inverter and the meters connected to it appear as separate devices with their own manufacturer, model and serial number.
- **Models**: every SunSpec model of the official catalog has a typed class. Inverters (101 to 103, 111 to 113), the DER AC measurement (701) and meters (201 to 204, 211 to 214) report power and energy; storage (713) and batteries (802) report the battery level. Common models such as nameplate (120), settings (121), status (122), batteries (802 to 805) and weather sensors (302, 307) have named classes, all others are `SunSpecModel{Id}`.

The marker is read at 40000 first, the address most devices use, then at 50000 and then at 0, one after another and paced by Connect Request Delay (see [Configuration](#configuration)). The next address is read when the device rejects the current one as unsupported (Modbus exceptions 1 to 3) or answers it with registers that are neither the marker nor all 0 or all 0xFFFF, such as another register map at 40000. Any other answer ends the search. Devices answer registers that are unmapped or not ready with all 0 or all 0xFFFF, also a device that is restarting at its real address, so such registers, a reply that does not fit the request (wrong number of registers, wrong function code or wrong unit), or a gateway error leave the unit missing until the next discovery; a timeout or a busy answer fails the connection, which is retried after the reconnect delay (see [Reconnect Delay](#reconnect-delay)). This way a device that misbehaves for a moment never gets reads at addresses it may not support, which can make it stop answering.

Values the device does not implement are shown as empty, and so are registers beyond the length a model reports and the values scaled by them. Percentages are fractions from 0 to 1 (shown as percent), and durations (`Secs`, `mSecs` and similar units) are time spans.

## Configuration

| Setting | Default | Description |
|---|---|---|
| Host Address | required | IP address or host name |
| Port | 502 | Modbus TCP port; SolarEdge uses 1502 |
| Unit IDs | 1 | Comma-separated Modbus unit IDs, 1 to 247 |
| Polling Interval | 10 s | 1 s to 1 h |
| Connect Request Delay | 100 ms | 0 to 1000 ms; pause between requests while connecting (discovery and initial load), 0 turns it off |
| Model Definitions Folder | none | Folder with SunSpec JSON files for models without a built-in class, see [Additional Models](#additional-models) |
| Blocks | none | Vendor blocks to read, see [Vendor Blocks](#vendor-blocks) |
| Log register dump | off | Logs all registers of the chain when it is discovered |

A configuration change restarts the connection.

Only configure unit IDs that exist. A unit ID the device does not answer at all (a timeout rather than an error response, common when connecting to a device directly instead of through a gateway) fails the connection for all units.

## Status

| Status | When | Status message |
|---|---|---|
| Stopped | No host address configured | "No host address configured" |
| Starting | Connecting, no error yet | "Connecting..." |
| Running | Connected and polling | Empty, or the missing units, such as "Unit 2 not found" or "No SunSpec unit found", followed by why a unit has no marker, such as ": no "SunS" marker at 40000" (the address that answered all 0 or all 0xFFFF), ": a reply that does not fit at 40000", ": no "SunS" marker at 40000, 50000 or 0" (no address held the marker, all 0 or all 0xFFFF) or ": no "SunS" marker at 40000, 50000 or 0 (all reads rejected)", with "for unit 2" when only some missing units have that cause, and the blocks that are not read |
| Error | The connection failed (stays set while waiting to reconnect), or the configuration is invalid | The cause and the next attempt, see [Reconnect Delay](#reconnect-delay), or the configuration error |

While a configured unit is missing or a vendor block is still pending, the device discovers its units again: first after one minute (or one polling interval, when longer), then twice as long after each attempt that finds the same units, up to once an hour. The interval starts over when a unit is found or lost, or the configuration changes. Each attempt briefly reconnects; the status stays Running meanwhile. A unit that a gateway cannot reach (Modbus exceptions 10 and 11) is skipped; the other units are still read. A gateway that does not answer at all for one unit instead fails the connection for all units, see [Configuration](#configuration). When a polled model ID no longer matches the discovered chain, for example after a firmware update, the device disconnects, waits one polling interval and discovers the chain again.

## Reconnect Delay

Every failure of a connection delays the next attempt, before and after the device's first discovery, also right after a planned rediscovery: a refused connection, a request timeout, a reply that does not fit its request, a Modbus exception response while connecting (for example 6, busy), a reset or closed connection, or any other error the connection reports. So does a connection that delivered no data, see [Values That Are Not Real](#values-that-are-not-real). Only an invalid configuration is not delayed this way. The first delay is 10 seconds. It doubles with each further failure, up to 10 minutes, with one attempt per delay. It starts over only after the device completed its initial load and a poll cycle that read data again, or after a configuration change. A request that the device rejects during a poll, for example with a busy response, does not end the connection and does not count as a failure. The status names the cause and the next attempt, for example "Connection refused: the device may accept only one Modbus TCP client; next attempt in 20 seconds". The other causes are "The device stopped answering", "The device answered with a reply that does not fit", "The device answered with Modbus exception N", "The device closed the connection", "The device cannot be reached" (for example an unreachable host or a name that does not resolve), "The device delivered no data for N seconds" and, for any other error, its message.

A device that accepts only one Modbus TCP client, and whose only connection another client holds, refuses each attempt, so once the delay has grown it is retried at most every 10 minutes, also after the other client let go.

## Values That Are Not Real

A device that is restarting, or a battery stack that is absent, can answer reads with zeros that look like valid values (a battery at 0 percent). Three mechanisms keep such values away from automations:

- **Guards:** every model is guarded by its model ID register, which is read with the model. While the device answers a model with another model ID than the one discovered, for example 0 while restarting, all values of that model (and its repeating groups) show as empty, and they all show again, also unchanged ones, on the first poll that reads the discovered ID again. A poll that fails, for example with a busy response, does not change the values, see **Unread values** for longer failures. The model ID itself keeps showing what the device answered, so a different non-zero ID still makes the device discover the chain again. A vendor block is guarded when its definition names a `guard` point, see [Vendor Blocks](#vendor-blocks).
- **No data:** while the device is unreachable, its values are cleared after three polling intervals, at least 60 seconds, without data. The model ID registers are kept. The state of the device itself (status, connection) is not affected. All values are back with the next connect. A planned rediscovery reconnects within about a second and never clears anything. A connection that delivers no data for two seconds longer than that, counted from its start or its last data, whichever is later, is ended so its values can be cleared, also while it stays connected and every request fails (for example a gateway whose device is offline), and the status says "The device delivered no data for N seconds; next attempt in N seconds", with the growing [reconnect delay](#reconnect-delay). Data from any configured unit counts toward that time.
- **Unread values:** a value that was not read for as many polls in a row as fit in that time (at least three), for example because a gateway answers exception 11 for a meter while the inverter on another unit keeps answering, shows as empty, and shows again, also when unchanged, on the first poll that reads it. The model ID registers become empty like the other values; the chain check ignores an empty one, and the next read or discovery sets it again. A read that fails for a moment does not change it. This needs a gateway that answers with an exception: a request that times out counts as a lost connection, so a gateway that does not answer at all for one unit drops the connection for all units.

Under all three, text points (manufacturer, model, version and serial number of a model or block) keep their last value, so logical device titles stay, for example while an inverter restarts.

## Power Directions

Inverters report their AC output as a measured circuit: production is export, so the measured power is negative while the inverter produces. Meters pass the device's power through unchanged; check the sign against a known load before relying on it.

## Additional Models

Models that are newer than the built-in catalog, or vendor models published in the SunSpec JSON format, can be added as files in the model definitions folder. They are read when the device connects. A file for a built-in model, a second file for the same model, and an invalid file (for example with null values, reserved or duplicate point names, or an `sf` that does not name a `sunssf` point of the point's group or an enclosing group) are logged and skipped. A model without any definition is shown as an unknown model with its ID, address and length. There is no default folder: set **Model Definitions Folder** in the device settings, a relative path starting at the data folder. `Files/SunSpec/Models` is a good choice, as the files then also show in HomeBlaze.

## Vendor Blocks

Some manufacturers keep values outside the SunSpec chain, in their own registers at fixed addresses. SolarEdge, for example, reports the charge level, power and energy counters of each battery stack in blocks at 0xE100 (57600) and 0xE200 (57856). A vendor block reads such registers over the same connection. Block points are always read only.

- **Opt-in only:** nothing outside the SunSpec chain is read unless a block is configured. A known block is suggested when the manufacturer in model 1, and optionally a model prefix, matches its definition; a suggestion is never read. Suggestions show in the edit dialog with an Add button, and the status says "1 known block available" or "N known blocks available".
- **Configuration:** each entry in `blocks` has a `name` (the path key, for example `Units[1]/Blocks[Battery1]/StateOfEnergy`), a `definition`, an `address` and an optional `unitId` (default: the first configured unit ID). A name starts with a letter, uses letters, digits and underscores only, and is unique across the device.
- **Spacing:** blocks on the same unit must be more than 2 registers apart, because the read planner bridges gaps of up to 2 registers and would otherwise read registers that belong to no block. A block within 2 registers of the SunSpec chain is reported as overlapping and is not read.
- **Built-in definitions:** `solaredge_battery` (SolarEdge battery stack). Its layout comes from solaredge-modbus-multi and evcc; SolarEdge does not publish it.
- **Guard:** a definition may name one point in an optional `guard` member, for example `"guard": "RatedEnergy"` in the built-in `solaredge_battery`. While all registers of that point read zero, the values of the block, the guard point included, show as empty, and all values show again on the first poll that reads a non-zero guard. This hides a battery stack that is absent or restarting and answers zeros. The guard must be a point name, not a pad, and the point must lie in the read ranges of the block, and its condition is "not all zero". An invalid guard makes the definition invalid, like every other definition error below. A definition without a guard is not guarded. Choose a point that is never zero while the device is healthy, such as a rated capacity.
- **Own definitions:** SunSpec JSON files in a `Blocks` folder next to the model definitions folder (with the suggested model definitions folder `Files/SunSpec/Models`, that is `Files/SunSpec/Blocks`; without a model definitions folder, none are read). A file has a `name` instead of an `id`, no ID and length points, and the optional `label`, `wordOrder`, `match`, `addresses` and `pointOptions`. A file with the name of a built-in definition replaces it. An invalid file, or a second file for the same name, is logged and skipped. While any file in the folder is skipped and at least one block is configured, the configuration is invalid: the device does not connect and its status names the file and the reason, so a broken file never leaves a built-in it should replace in place. Fix or remove the file, then save the device settings again. Undocumented registers are `pad` points. A pad of up to 2 registers between two points is read together with them, because the read planner bridges gaps of up to 2 registers (the built-in `Reserved1` is read this way); only longer pads are skipped. A register that must never be requested therefore needs a gap of at least 3 unread registers: put it in a pad of at least 3 registers, or split the definition into separate blocks.
- **Rules for definitions:** point sizes must be at least 1. `addresses` are the usual addresses, used only for suggestions; each must fit (address plus length at most 65536) and none may repeat. An unknown `wordOrder` value is rejected. `pointOptions` set `minimum` and `maximum` (in the point's own unit, so 0 to 100 for a percentage, and a value outside reads as empty) and `cumulative`. A point with a scale factor (`sf`) cannot have a range, and `sf` must name a `sunssf` point of the same block. Unknown members at the top level, in `match` and in a `pointOptions` entry make the file invalid, so a misspelled member never falls back to its default.
- **Probe:** at every connect, each configured block is read once before polling. The outcome is one of Active, Rejected (the device answered with an exception), Malformed (the device answered with a reply that does not fit the request, which usually means the definition does not match the device), NotAnswered (timeout or lost connection) or Overlapping. A Rejected, Malformed or NotAnswered block is not read again until its configuration or definition changes or the application restarts, and the status names it. Block states survive reconnects and changes to other settings except the host address and port, but they are kept in memory only: after an application restart every configured block is probed again. Remove a block the device did not answer to avoid that probe after a restart. To probe a block again, rename it, or remove it, save and add it again. Do not change its address, which would read a different range. A block that times out while polling is probed once more at the next connect before it is switched off. A block whose probe reads were all answered with busy or gateway errors stays Pending, is not polled, is named in the status, and is probed again by the next rediscovery, like a missing unit.

Some SolarEdge firmware does not answer a read of registers it does not support and then stops answering Modbus altogether, until Modbus is switched off and on in the installer app or the inverter restarts. Only enable blocks your device supports.

## Register Dump

Enable "Log register dump" to log the raw registers of every model in the chain. The dump is logged on the first discovery after a configuration change and whenever the chain changes. The dump can be replayed in tests, which is the easiest way to report a device that is not read correctly.

## SolarEdge

- Modbus TCP must be enabled by the installer in SetApp (Site Communication, Modbus TCP). The port is 1502.
- After enabling it, connect within about 2 minutes the first time.
- SolarEdge accepts only one Modbus TCP client at a time. A refused connection usually means another client (another home automation system, an energy manager, the installer app) is connected. A refused connection backs off (see [Reconnect Delay](#reconnect-delay)), so another client that briefly holds the only connection can keep HomeBlaze away for up to 10 minutes after the connection is free again. Keep other clients off the inverter.
- Connecting at full speed made a Nexis inverter stop discharging its battery for about 17 seconds. That is why the connect is paced by default: see Connect Request Delay in [Configuration](#configuration).
- Meters connected to the inverter appear as their own logical devices.
- Battery data outside the SunSpec models (the SolarEdge battery registers at 0xE100 and 0xE200) is read with a [vendor block](#vendor-blocks), which you enable yourself.

## Known Limitations

- Some timestamps, which SunSpec stores as seconds since 2000, are shown as durations.
- Enum and bitfield points of models from own definitions and of vendor blocks show their number, not their symbol name, because their properties are created at runtime as plain integers. The built-in models show names. For example, the SolarEdge battery block shows Status 6 for PRESERVE_CHARGE; the symbols are listed in the block definition.
- The DeviceAddress point of the SolarEdge battery block shows the last four digits of the serial number as a number (17712, which is 0x4530, for serial 63104530) on a Nexis with firmware SMCU 0.4.47, not an address. Ignore it; it will become a pad.
- The nine harmonics text points of model 64411 (150 registers each) cost two requests each per poll, plus a second read of both requests in the same poll when they change, and a text that changes faster than one pair of reads is not applied.

## Network

Modbus TCP has no authentication. Keep the port inside your network and never forward it on the router.

## Implementation Details

### Model Classes and the Generator

The model classes in `Namotion.Devices.SunSpec/Models/Generated` are generated from the official SunSpec JSON definitions, which are embedded unmodified in the library (`Definitions/Json`, pinned to a commit of [sunspec/models](https://github.com/sunspec/models)). The console tool `Namotion.Devices.SunSpec.Generator` writes one `[InterceptorSubject]` class per model, with a `[ModbusRegister]` and a `[State]` attribute per point:

- Point names are used verbatim as property names (`W`, `W_SF`, `TotWhImp`), group classes and enums use the class name as prefix (`SunSpecMpptModuleGroup`, `SunSpecInverterSt`).
- Scaled measurements are `decimal?`, durations `TimeSpan?`, text `string?`, enumerations and bit fields generated enums, all other integers their raw type. Percentages get `Scale = 0.01` on top of their scale factor, so they arrive as fractions.
- `overrides.json` gives friendly names to the models a home installation is likely to meet and merges families with the same layout into one class (`SunSpecInverter` for 101 to 103, `SunSpecAcMeter` for 201 to 204). All other models are `SunSpecModel{Id}`.
- Capabilities such as `IPowerMeter` or `IBatteryState` are hand-written partial classes next to the generated ones (`Models/SunSpecInverter.cs`).

To update the definitions, copy the files of a newer commit, update the commit in `Definitions/Json/README.md` and run `dotnet run --project src/HomeBlaze/Namotion.Devices.SunSpec.Generator -- src/HomeBlaze/Namotion.Devices.SunSpec/Models/Generated`. A test fails when the checked-in classes differ from the generator output, and the generator fails when a family's layouts differ or a generated name collides.

### Scale Factors

Scaling stays in the Modbus connector, so a value and its scale factor always come from the same poll and never tear. A point scaled by a scale factor of its own block uses `ScaleFactorProperty`; a repeating group whose scale factors live in its parent (the module groups of model 160) implements `IModbusScaleFactorProvider` and returns a reference to the parent's property. The connector resolves these links once per connect; see [Modbus connector: register mapping](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/connectors-modbus.md) for the rules.

### Discovery

`SunSpecDevice` owns the Modbus source and implements `IModbusDiscovery`, so discovery runs on every connect before the registers are bound:

1. For each unit ID the chain reader reads the "SunS" marker at 40000, 50000 and 0, moving on only when the device rejects an address or answers it with data that is neither the marker nor all 0 or all 0xFFFF (see [How It Works](#how-it-works)), and walks the model headers (ID and length) until the end marker 0xFFFF, in reads of at most 125 registers. Each body is read together with the two header registers of the next model when the read stays within 125 registers, so discovery takes about one request per model; a device that rejects such a read gets the body and the header read separately, and after one rejected combined read the rest of the walk reads bodies and headers separately. A chain longer than 500 models, with a model that ends so far past the marker that the header read after it would end more than 10000 registers past the marker (checked before the model is read, so a chain at 0 or 40000 never reaches the next marker address) or with a model ID 0 (a device that is still starting may answer with zeros) is rejected for that unit, and so is a reply inside the chain that does not fit its request.
2. Each Common model starts a logical device. Each model becomes a generated class, a dynamic model (user definition) or an unknown model; an existing subject is kept when its address, ID and length are unchanged, so the UI and history keep their references across reconnects.
3. Repeating groups are resolved from the counts the device reports and created as child subjects.
4. Registers beyond the length a device reports for a model, and the values scaled by them, are excluded from polling.
5. Each discovered model ID is written to the model's `ModelIdRegister`, which is polled with the model (register gap 2). The status loop compares it with the discovered ID and restarts the connection when the device's chain changed.

### Dynamic and Unknown Models

A user definition is parsed and validated when the source starts (point and group names must be unique and must not hide built-in members); parsed definitions are cached by file content, so an unchanged file keeps its subjects across restarts. A dynamic model adds one registry property per point at runtime, with the same register and state attributes the generator writes, so it is polled and displayed like a generated model. An unknown model only maps its ID register.

### Vendor Blocks

`Blocks/` holds the block subjects, the probe and the suggestions, and `Blocks/Definitions/` the definition format, the built-in definitions and the user definitions folder. Block points are mapped read only. The Modbus range mapping behind `minimum` and `maximum` is described in [Modbus connector: register mapping](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/connectors-modbus.md).

### Tests

The tests run against `SunSpecTestServer`, a FluentModbus server that lays out chains from the definitions and rejects reads outside the chain like a real device, and against device dumps from [pysunspec2](https://github.com/sunspec/pysunspec2). A register dump logged by this device can be replayed with `SunSpecTestChain.FromDump`.

## References

- [SunSpec Alliance](https://sunspec.org) (information model specifications)
- [sunspec/models](https://github.com/sunspec/models) (JSON model definitions)
- [sunspec/pysunspec2](https://github.com/sunspec/pysunspec2) (reference implementation and test data)
- [SolarEdge SunSpec technical note](https://knowledge-center.solaredge.com/sites/kc/files/sunspec-implementation-technical-note.pdf)
