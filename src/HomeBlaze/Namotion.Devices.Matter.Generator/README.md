# Namotion.Devices.Matter.Generator

This document explains how `Namotion.Devices.Matter.Generator` produces the cluster subjects in `Namotion.Devices.Matter.Clusters` and how to change which commands become operations. It is for maintainers of the generator. The device documentation describes what users see of the generated subjects.

## How the generator works

The generator is a console tool. Its output is checked in, so building `Namotion.Devices.Matter` does not run it. It reads the same data model as [Namotion.Matter.Generator](../Namotion.Matter.Generator/README.md), through `DataModelLoader.LoadBuiltIn()`, the operation lists in `operations.json` and the state rules and units in `states.json`. The subjects carry HomeBlaze's `[Operation]` attribute, so they come from this generator instead of the protocol generator, which uses no HomeBlaze types.

`SubjectCodeWriter` writes one `[InterceptorSubject]` class per cluster, `<Cluster>Cluster.g.cs`, deriving from `MatterCluster`, which holds the global attributes. Only classes with a cluster ID get a subject: the ID-less base classes, `Globals` and `DeviceTypes` get none, and neither do manufacturer-specific clusters, which the data model does not contain.

```csharp
[InterceptorSubject]
public partial class OnOffCluster : MatterCluster
{
    public partial bool? OnOff { get; internal set; }
    public partial Definition.StartUpOnOffEnum? StartUpOnOff { get; internal set; }

    internal override void ApplyAttribute(uint attributeId, MatterValue value) { switch (attributeId) { ... } }

    [Operation(Title = "Toggle")]
    public Task ToggleAsync(CancellationToken cancellationToken = default) => ...;

    public Task SetOnTimeAsync(ushort value, CancellationToken cancellationToken = default) => ...;
}
```

- **Attributes** are nullable tracked properties with `internal set`, in specification units unless `states.json` gives them a unit (see [Changing the units](#changing-the-units)), and `[State]` by rule (see [Changing the state rules](#changing-the-state-rules)); `null` means not supported, not reported or unavailable. They have the types of the generator model, including its type overrides, so a count of seconds such as `OccupancySensing.HoldTime` is a `TimeSpan?` and a local time a `DateTime?` of kind `Unspecified`. `ApplyAttribute` decodes a `MatterValue` into the property, so applying an update uses no reflection.
- **Writable attributes** get a `Set...Async` method instead of an intercepted setter, because a Matter write is a network round trip that can fail. The new value arrives as an attribute update.
- **Commands** become methods. A command with a payload also gets an overload that takes the payload class of `Namotion.Matter.Clusters`, which can set every field.
- **Operations.** A request command gets `[Operation]` when it answers with a status and every mandatory field has a type the operation dialog can enter, titled with the humanized command name, such as `Move to level with on/off`. Integers up to 16 bits widen to `int` and `uint32` to `long`, converted back with a range check that throws `ArgumentOutOfRangeException`. Times (`DateTimeOffset`, a local time as `DateTime`) and durations (`TimeSpan`) keep the field type; the method converts each to its wire count before it builds the request, so a value the wire type cannot hold, or a fraction of its unit, throws `ArgumentOutOfRangeException` or `ArgumentException` naming the parameter. A duration field named with a `Seconds` suffix, such as `Groupcast.GroupcastTesting.DurationSeconds`, drops the suffix in its parameter name (`duration`), unless another field has that name. A bitmap parameter is required, except for the fields `optionalBitmaps` names.
- **Optional and nullable fields** take a nullable parameter. Null leaves the field out when the specification lets a client leave it out (optional conformance), because the operation dialog sends null for an input left empty, which means not given: `ValveConfigurationAndControl.OpenAsync` without a duration takes the valve's default duration. Null is sent as null when the specification requires the field where its condition holds (mandatory conformance with a condition, such as `MediaPlayback.ActivateAudioTrack.AudioOutputIndex`), or when `nullSentAsNull` names the field because the specification gives null a meaning of its own, such as the stream IDs of a WebRTC offer, where null requests automatic stream assignment and an absent field no stream. The method's remarks say which null does what. A command with an optional and nullable field also gets the overload that takes the payload class, which sets each such field absent or null explicitly, such as `OpenDuration = null`, which opens the valve until it is closed.
- **Events** become one record per event, such as `SwitchInitialPressEvent`, deriving from `MatterEvent`, which wraps the event payload of `Namotion.Matter.Clusters`. The cluster subject implements `IObservable<T>` for each of its events.
- A factory creates the subject of a cluster by its ID, or returns null for a cluster without a subject.

## Changing the operation lists

`operations.json` holds five lists, each explained by a comment in the file:

- `denied`: clusters (`Cluster`) and commands (`Cluster.Command`) that administer the device, the fabric, access, keys, certificates, PINs or the network. Their methods get no `[Operation]`, so neither the operation dialog nor agents offer them; code can still call them.
- `confirmedCommands`: commands (`Cluster.Command`) that are not timed and unlock, open, disable a safety or parental protection, or start something hazardous. The commands of the Actions cluster are among them, because a bridge defines the actions and they can open things. Their `[Operation]` requires a person's confirmation, which also keeps agents from them.
- `unconfirmedTimedCommands`: timed commands whose `[Operation]` requires no confirmation, because they only make the device safer, such as `DoorLock.LockDoor`. Every other timed command (`CommandDefinition.IsTimed`) that gets an `[Operation]` requires confirmation.
- `nullSentAsNull`: optional and nullable fields whose null parameter is sent as null instead of leaving the field out, because the specification gives null a meaning of its own.
- `optionalBitmaps`: bitmap fields whose parameter may be left empty, which sends no flags. A bare field name matches that field in every command, `Cluster.Command.Field` one field, also in `nullSentAsNull`.

Names are the C# names of `Namotion.Matter.Clusters`. Generation fails with `InvalidDataException` on an entry that names no cluster or command, on a confirmed command that is timed or gets no `[Operation]`, on an unconfirmed timed command that is not timed or gets no `[Operation]`, on an optional bitmap that matches no mandatory bitmap field of an operation, and on a `nullSentAsNull` entry that matches no optional and nullable parameter whose null would leave the field out. Decide for every new operation which list it needs, by the rules above: `GeneratedSubjectTests` compares every generated `[Operation]` with its title, purpose, confirmation and user interface flag against a checked-in snapshot, so a new data model or a changed list shows each operation it adds or changes as a diff, accepted by replacing the `.verified.txt` file with the test's `.received.txt`. The reasons for the lists are in the design decisions of the device documentation.

## Changing the state rules

Every cluster-specific attribute gets `[State]` unless a rule says otherwise; the five global attributes, which `MatterCluster` declares by hand, get none. `StateRules.Classify` applies the rules in order:

1. Type rules in code: a byte string or a list of byte strings is no state, and a bool, an enum or a bitmap gets `IsDiscrete = true`. Every other type is state; history decides by type whether it records the value (`HistoryEligibility`), so times, durations, structs and lists are state that history does not record.
2. `excludedClusters`: clusters whose attributes are no state, unless `includedAttributes` names one.
3. `excludedAttributes`: attributes of other clusters that are no state. Exclude only what a HomeBlaze class maps on every endpoint that has the attribute, or a duplicate of another attribute; a value mapped on some endpoints only stays state and is recorded at both paths.
4. `notHistorized` gets `IsHistorized = false`, for values that change too fast to record; `cumulative` gets `IsCumulative = true`, for counters that only grow.

A unit and state are independent: an attribute with a unit is a decimal in that unit whether it is state or not, and its `[State]` names the unit (see [Changing the units](#changing-the-units)). Each list is explained by comments in the file, grouped by reason; entries are `Cluster` or `Cluster.Attribute` with C# names. Generation fails with `InvalidDataException` on:

- an excluded cluster or an attribute entry that names nothing
- an included attribute of a cluster that is not excluded, or of a byte string type
- an excluded attribute that is no state anyway
- a not historized attribute that is no state, or a cumulative attribute that is not a numeric state attribute; an included attribute may carry either flag
- an entry that appears twice in one list, or in both `includedAttributes` and `excludedAttributes`

`GeneratedStateTests` compares every state attribute with its type and flags, and every attribute with a unit that is not state, against a checked-in snapshot, so a new data model or a changed entry shows as a diff, accepted by replacing the `.verified.txt` file with the test's `.received.txt`. The same class tests each type rule and each failure.

## Changing the units

`states.json` gives attributes and command fields a HomeBlaze unit (a `StateUnit` member) in two lists, each explained by a comment in the file:

- `semanticUnits`: the semantic Matter types, by specification name, such as `temperature` or `power-mW`. Every attribute and command field of the type gets the unit; struct fields and event fields stay in specification units.
- `scales`: attributes (`Cluster.Attribute`) and command fields (`Cluster.Command.Field`), with C# names, whose unit only the specification text defines, such as `RelativeHumidityMeasurement.MeasuredValue` (100 × %), and the 10 Thermostat attributes of the types `SignedTemperature`, `UnsignedTemperature` and `TemperatureDifference`, which the data model resolves to their integer types.

An entry has a `unit` and either a `factor`, the HomeBlaze value of one wire step, or a `conversion`. The factor decides the generated code:

| Factor | Property and parameter | Read | Write |
|---|---|---|---|
| 1, the default | keeps its integer type | as is | as is |
| 1 divided by an integer, such as `0.01` | `decimal` | `value.GetInt16() / 100m`, which keeps the decimal normalized (21.5, not 21.50) | `MatterUnits.ToWire(value, 100m, short.MinValue, short.MaxValue, nameof(value))` |
| an integer, such as `100` | `decimal` | `value.GetUInt16() * 100m` | none: attributes that are not writable only, since a write would divide by the factor |

`ToWire` throws `ArgumentOutOfRangeException` for a value outside the range of the wire type and `ArgumentException` for a value off its step, before the request is sent. The `[State]` of a state property names the unit, `[State(Unit = ...)]`, and the parameter gets `[OperationParameter(Unit = ...)]`; the unit `Default`, a value without unit such as a power factor, names none and gives no parameter attribute. A field of a command that has only the method taking its payload class gets no parameter and stays in specification units. The only conversion is `LogLux`, which reads a `uint16` illuminance in 10,000 × log10(lux) + 1 as lux with `MatterUnits.FromLogLux` and applies to attributes that are not writable only.

To add an entry, read the attribute's description in the model resources of matter.js (`@matter/model`, `dist/esm/standard/resources`) or the specification, choose the `StateUnit` it is in, and add the entry with a comment that cites the specification's unit. HomeBlaze percent is a fraction from 0 to 1, so 0.01 % is a factor of `0.0001`. A value whose unit the device reports at run time, such as a concentration or a `ScaledValue`, gets no entry.

`UnitRules`, which the generator builds next to `StateRules`, reads the lists, and both the code writer and the tests use it. Generation fails with `InvalidDataException` on:

- a scale that names no attribute or request command field, or a field of a command that has only the method taking its payload class
- a scale on an attribute or field whose semantic type has a unit
- a unit on a type that is not a signed integer or an unsigned integer of up to 32 bits, such as a string, an enum or a `uint64`
- a factor that is neither an integer nor 1 divided by an integer
- an integer factor other than 1 on a writable attribute or a command field
- a factor other than 1 on a writable attribute or a command field of a 24, 40, 48 or 56-bit wire type, whose range is narrower than the range of its C# type, which the write checks
- an unknown `conversion`, a `conversion` together with a `factor`, a `conversion` on a writable attribute or a command field, or `LogLux` on another wire type than `uint16`
- a `semanticUnits` key that matches no attribute or command field

The snapshot of `GeneratedStateTests` shows the conversion of every attribute and command parameter with a unit. `GeneratedUnitTests` tests each failure above and reads, writes and invokes converted values through a fake server.

## Regenerating

Regenerate after a change to this generator, to `operations.json`, to `states.json` or to the data model of `Namotion.Matter.Generator`, run from the repository root:

```bash
dotnet run --project src/HomeBlaze/Namotion.Devices.Matter.Generator -- src/HomeBlaze/Namotion.Devices.Matter/Clusters
```

`GeneratedSubjectTests` in `Namotion.Devices.Matter.Tests` generates in memory and compares with the checked-in files, so a change without regeneration fails the tests. The same class holds the operation snapshot and tests the operation lists, required and optional bitmap parameters and the titles.
