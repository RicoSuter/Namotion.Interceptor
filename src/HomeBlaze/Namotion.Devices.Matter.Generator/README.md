# Namotion.Devices.Matter.Generator

This document explains how `Namotion.Devices.Matter.Generator` produces the cluster subjects in `Namotion.Devices.Matter.Clusters` and how to change which commands become operations. It is for maintainers of the generator. The device documentation describes what users see of the generated subjects.

## How the generator works

The generator is a console tool. Its output is checked in, so building `Namotion.Devices.Matter` does not run it. It reads the same data model as [Namotion.Matter.Generator](../Namotion.Matter.Generator/README.md), through `DataModelLoader.LoadBuiltIn()`, and the operation lists in `operations.json`. The subjects carry HomeBlaze's `[Operation]` attribute, so they come from this generator instead of the protocol generator, which uses no HomeBlaze types.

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

- **Attributes** are nullable tracked properties in specification units, with `internal set` and without `[State]`; `null` means not supported, not reported or unavailable. They have the types of the generator model, including its type overrides, so a count of seconds such as `OccupancySensing.HoldTime` is a `TimeSpan?` and a local time a `DateTime?` of kind `Unspecified`. `ApplyAttribute` decodes a `MatterValue` into the property, so applying an update uses no reflection.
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

## Regenerating

Regenerate after a change to this generator, to `operations.json` or to the data model of `Namotion.Matter.Generator`, run from the repository root:

```bash
dotnet run --project src/HomeBlaze/Namotion.Devices.Matter.Generator -- src/HomeBlaze/Namotion.Devices.Matter/Clusters
```

`GeneratedSubjectTests` in `Namotion.Devices.Matter.Tests` generates in memory and compares with the checked-in files, so a change without regeneration fails the tests. The same class holds the operation snapshot and tests the operation lists, required and optional bitmap parameters and the titles.
