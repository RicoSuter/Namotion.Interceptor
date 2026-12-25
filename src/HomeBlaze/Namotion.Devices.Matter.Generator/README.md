# Namotion.Devices.Matter.Generator

This document explains how `Namotion.Devices.Matter.Generator` produces the cluster subjects in `Namotion.Devices.Matter.Clusters` and how to change which commands become operations. It is for maintainers of the generator. The device documentation describes what users see of the generated subjects.

## How the generator works

The generator is a console tool. Its output is checked in, so building `Namotion.Devices.Matter` does not run it. It reads the same data model as [Namotion.Matter.Generator](../Namotion.Matter.Generator/README.md), through `DataModelLoader.LoadBuiltIn()`, and the operation lists in `operations.json`. The subjects carry HomeBlaze attributes (`[State]`, `[Operation]`), so they come from this generator instead of the protocol generator, which uses no HomeBlaze types.

`SubjectCodeWriter` writes one `[InterceptorSubject]` class per cluster, `<Cluster>Cluster.g.cs`, deriving from `MatterCluster`, which holds the global attributes. The manufacturer clusters and the clusters the protocol generator leaves out get no subject.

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
- **Operations.** A request command gets `[Operation]` when it answers with a status and every mandatory field has a type the operation dialog can enter, titled with the humanized command name, such as `Move to level with on/off`. Integers up to 16 bits widen to `int` and `uint32` to `long`, converted back with a range check that throws `ArgumentOutOfRangeException`. Times (`DateTimeOffset`, a local time as `DateTime`) and durations (`TimeSpan`) keep the field type, and writing one throws for a value the wire type cannot hold. A bitmap parameter is required, except for the fields `optionalBitmaps` names.
- **Optional and nullable fields** take a nullable parameter. Null leaves the field out when the specification lets a client leave it out (optional conformance), because the operation dialog sends null for an input left empty, which means not given: `ValveConfigurationAndControl.OpenAsync` without a duration takes the valve's default duration. Null is sent as null when the specification requires the field where its condition holds (mandatory conformance with a condition, such as `MediaPlayback.ActivateAudioTrack.AudioOutputIndex`). A command with a field whose null is left out also gets the overload that takes the payload class, which sends a present null, such as `OpenDuration = null`, which opens the valve until it is closed.
- **Events** become one record per event, such as `SwitchInitialPressEvent`, deriving from `MatterEvent`, which wraps the event payload of `Namotion.Matter.Clusters`. The cluster subject implements `IObservable<T>` for each of its events.
- A factory creates the subject of a cluster by its ID, or returns null for a cluster without a subject.

## Changing the operation lists

`operations.json` holds three lists, each explained by a comment in the file:

- `denied`: clusters (`Cluster`) and commands (`Cluster.Command`) that administer the device, the fabric or access. Their methods get no `[Operation]`, so neither the operation dialog nor agents offer them; code can still call them.
- `confirmedCommands`: commands (`Cluster.Command`) that unlock or open access. Their `[Operation]` requires a person's confirmation, which also keeps agents from them.
- `optionalBitmaps`: bitmap fields whose parameter may be left empty, which sends no flags. A bare field name matches that field in every command, `Cluster.Command.Field` one field.

Names are the C# names of `Namotion.Matter.Clusters`. Generation fails with `InvalidDataException` on an entry that names no cluster or command, and on an optional bitmap that matches no mandatory bitmap field of an operation. The reasons for the lists are in the design decisions of the device documentation.

## Regenerating

Regenerate after a change to this generator, to `operations.json` or to the data model of `Namotion.Matter.Generator`, run from the repository root:

```bash
dotnet run --project src/HomeBlaze/Namotion.Devices.Matter.Generator -- src/HomeBlaze/Namotion.Devices.Matter/Clusters
```

`GeneratedSubjectTests` in `Namotion.Devices.Matter.Tests` generates in memory and compares with the checked-in files, so a change without regeneration fails the tests. The same class tests the operation lists, required and optional bitmap parameters and the titles.
