# Matter Code Generation

This document explains how `Namotion.Matter.Generator` produces the types in `Namotion.Matter.Clusters`, why its data comes from matter.js, and what a switch to another source involves. For the generated types and the update procedure, see [Cluster Types](../matter.md#cluster-types). This document is for maintainers of the generator.

## How the generator works

The generator is a console tool. Its output is checked in, so building `Namotion.Matter` needs neither the generator nor Node.

1. **Export.** `src/Namotion.Matter.Tests/Integration/node/export-model.mjs` loads the standard model of matter.js (`@matter/model`, through `@matter/main/model`) and writes `src/Namotion.Matter.Generator/DataModel/matterjs-model.json`: every cluster with its own features, attributes, commands, events and datatypes, the global attributes and types, and the device types. It keeps matter.js's names and IDs and writes what matter.js resolves: the effective type of an element a derived cluster restates, nullability, writability, timed commands, and the conformance as its first term plus whether it is conditional. Inline enums and structs get a name after their field, and a command whose fields are another command's names it in `payloadOf`. The file holds no descriptions and is sorted, so it diffs well. It is the only file Node produces, and it is vendored with matter.js's `LICENSE` and a `NOTICE`.
2. **Intermediate model.** `Parsing/MatterJsModelReader` reads the export into raw definitions (`Parsing/RawDefinitions.cs`): clusters with an optional base, typed by name. `ClassPlanner`, `TypeResolver`, `PayloadPlanner` and the factories resolve inheritance and type ownership into the public `DataModelDefinition` (`Model/Definitions.cs`), which `DataModelLoader.LoadBuiltIn()` returns. A derived class declares only the types it changes, a base class without ID keeps only the types concrete clusters use, and `ModelValidator` fails generation on a name that would not compile.
3. **Emitter.** `ClusterCodeWriter` writes one file per class with the IDs, `CommandNames`, enums, bitmaps, structs and payload classes, and `DeviceTypes`. `MatterTypes` maps each Matter type to its C# type and to the `MatterValue` read and `IMatterValueWriter` write calls, so generated code uses no reflection.
4. **Generated shape.** [Cluster Types](../matter.md#cluster-types) describes the generated classes. A request and its response may share a command ID (Groups' `AddGroup` and `AddGroupResponse`), so the generator keys commands by ID and direction.
5. **Regenerate and compare.** `GeneratedCodeTests` generates in memory and compares with the checked-in files, so a generator or export change without regeneration fails the build. The generated namespace is left out of the public API snapshot.
6. **Version pin.** The integration tests' `package.json` pins `@matter/main` and `matter-server`; the export records the `@matter/model` version it was made from, and `MatterJsModelVersionTests` fails when that differs from the version `package-lock.json` installs, or when `NOTICE` names another version. The integration test `MatterWireNameTests` compares every generated command, event and field name with the model of the server's matter.js.

## Decision: the data source

**Chosen: the matter.js model** (`@matter/model`, Apache-2.0 by the matter.js authors), at the version matterjs-server runs. The library talks only to matterjs-server, which encodes names and payloads through this model, so the generated wire names agree with the server by construction: the name test reports 0 deviations, and the generator has no wire name override.

The alternatives were prototyped with the same intermediate model and emitter:

| | matter.js model (chosen) | connectedhomeip `data_model` XML | connectedhomeip ZAP XML |
|---|---|---|---|
| License | Apache-2.0 | CSA notice in every file: internal use only, no publication, no derived works | Apache-2.0 |
| Front end | 399 lines (176 Node export, 223 C# reader and naming) | 408 lines (XML reader, port of matter.js's `camelize`) | about 806 lines (reader, type scope, ZAP type names, `camelize` port) |
| Clusters generated | 129 (Matter 1.6.1) | 129 (Matter 1.6.1) | 147, including 19 unratified |
| Attributes, commands | 1,024, 405 | 1,013, 387 (measured before requests and responses sharing an ID were kept) | 1,153, 464 |
| Deviations from the server's model | 0 | 1 (handled by an override) | 85 |
| Naming overrides | 4 type names (1 needed against a collision) | 1 wire name, 4 shared payloads | 1 wire name |
| `Namotion.Matter.dll` Release, at the time of the comparison | 742,912 bytes | 711,680 bytes | 857,600 bytes |

After later simplifications of the generated code, the current `Namotion.Matter.dll` Release build is 726,016 bytes.

- **connectedhomeip `data_model` XML** is extracted from the specification and closest to it, but every file carries the Connectivity Standards Alliance notice that allows internal use only and forbids publishing it or creating derived works. Rejected: it could neither be vendored nor be the source of checked-in output.
- **connectedhomeip ZAP XML** (`src/app/zap-templates/zcl/data-model/chip`) is Apache-2.0 and the source of the official SDK's generated code, but it is the SDK's working copy rather than a specification release: its files come from about 40 specification commits, it includes unratified clusters and legacy elements, and it has data errors (the field tags of `Channel.GetProgramGuide`) and flattened enum types (`DlLockState` for Door Lock's `LockStateEnum`). Against the server's model it deviates in 85 places. Rejected: matterjs-server would reject or misread part of what it describes.

Trade-offs of the choice, accepted:

- The export reads matter.js's model API beyond its element data (shadows, effective types, member scopes), which can change in a minor version. Check the export's diff on each version bump.
- The model's descriptions live in a separate resources module, which the export does not load, so enum items, bits and features have no summaries in the generated docs. matter.js has no display names for device types, so `DeviceTypes.GetName` returns `OnOffLight` rather than "On/Off Light", and it marks no cluster as provisional.
- matter.js corrects and extends the specification data in places: it types deprecated attributes, adds the implicit `FabricIndex` field to fabric-sensitive events, and types status fields as `status`. These are what the server sends.

## How to switch the source

A different source needs a new front end only: something that produces the raw definitions of `Parsing/RawDefinitions.cs`. Its contract:

- Clusters by name with an optional ID, revision and base cluster name; features by bit with code and name; attributes by ID with type name, list entry type name, nullable, writable and conformance.
- Commands by ID and direction (request or response), with the response command's name, timed, conformance and fields; a command that takes another command's fields names that command.
- Events by ID with priority, conformance and fields; fields by tag with type name, list entry type name, nullable and conformance.
- Enums with item values, bitmaps with bit ranges, structs with fields (fabric-scoped ones with their `FabricIndex` field at tag 254), aliases of a primitive, per cluster and global.
- Types referenced by the names `MatterTypes` maps (`uint8`, `epoch-s`, `attrib-id`, ...) or by datatype name, optionally qualified by the declaring cluster; names whose matter.js property name differs from the name with a lower case first letter, with that property name; device types by ID with name and revision.

The files that change are the export or its replacement, `Parsing/MatterJsModelReader.cs`, `DataModelLoader.cs` and the vendored data with its license and notice, plus `MatterTypes` if the source spells primitive types differently. Then verify:

- Regenerate and review the diff of `src/Namotion.Matter/Clusters`: every change is either a correction or a regression of the source.
- Run `MatterWireNameTests` against the server: it must report no deviation, since the server keeps encoding through matter.js.
- Run the unit tests, including the snapshot of `ClusterCodeWriterTests` and the payload tests of `GeneratedTypeTests`.

## Other decisions

- **Sealed classes instead of records.** Records add value equality, `ToString`, `with` and a copy constructor to each of the several hundred generated types, which doubles `Namotion.Matter.dll` (1.4 MB instead of 0.7 MB), and no consumer needs record equality: changed values are detected on `MatterValue`, which compares by content.
- **The generated namespace outside the public API snapshot.** Several thousand lines that change with every model update would bury hand-written API changes. The regenerate-and-compare test, the snapshot of one generated class and the loader tests guard the generated API instead.
- **One nullable property for an optional nullable field.** A field that is both optional and nullable, such as `ValveConfigurationAndControl.OpenRequest.OpenDuration`, maps to one `T?` whose null leaves the field out, so an explicit null cannot be sent, which no consumer needs; the generator says so in the property's XML documentation.
- **C# names from matter.js names.** A C# name is matter.js's property name with an upper case first letter, which the export carries, instead of a port of matter.js's `camelize` applied to specification names. The port was exact but had to follow matter.js's changes; overrides remain only for names that would not compile or read badly.
- **One version pin.** The export reuses the integration tests' Node packages instead of pinning `@matter/model` separately, so the generated types and the server under test cannot drift apart, and a test fails when the vendored export is stale. Node is needed only to refresh the export.
