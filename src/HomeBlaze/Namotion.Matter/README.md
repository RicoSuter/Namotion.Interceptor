# Namotion.Matter

The `Namotion.Matter` library controls Matter devices from .NET. It talks to the [Open Home Foundation Matter Server](https://github.com/matter-js/matterjs-server) (matterjs-server, based on matter.js), which owns the Matter fabric, commissioning (also over Bluetooth), secure sessions, subscriptions, OTA updates and the Thread dataset. The library exposes the server through `IMatterController`, an API in Matter terms that does not depend on the server's JSON shapes.

Dependencies: [Microsoft.Extensions.Logging.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions) (MIT). matterjs-server is a separate process (Apache-2.0).

## Running the Server

matterjs-server needs host networking for IPv6 link-local addresses and mDNS. Its WebSocket API has no authentication, so it should listen on a Unix socket or on a trusted network only. The image runs as user 1000, so its storage folder, which also holds the socket, must belong to that user, and the client must be allowed to open the socket:

```bash
sudo install -d -m 700 -o 1000 -g 1000 /srv/matter
docker run -d --name matterjs-server --restart=unless-stopped --network=host \
  -v /srv/matter:/data \
  ghcr.io/matter-js/matterjs-server:1.6.1@sha256:5591f9f65926ca4b13b34cfd9c9888cb9d9ee9f147fe0b04c8e025cbeeee0eb7 \
  --listen-address /data/matter.sock
```

The server must speak API schema version 14 or newer, which is matterjs-server 1.5.0 or newer.

## Connecting

```csharp
using Namotion.Matter.Events;
using Namotion.Matter.Server;

await using var controller = await MatterServerController.ConnectAsync(new Uri("unix:///srv/matter/matter.sock"));

var nodes = await controller.StartListeningAsync();
await foreach (var controllerEvent in controller.Events.ReadAllAsync(cancellationToken))
{
    if (controllerEvent is MatterAttributeUpdatedEvent { Path: { Cluster: 6, Attribute: 0 } } updated)
    {
        Console.WriteLine($"Node {updated.NodeId} endpoint {updated.Path.Endpoint} is {(updated.Value.GetBoolean() ? "on" : "off")}");
    }
}
```

`IMatterController`, `AttributePath`, `CommandPath`, `EventPath`, `MatterNode`, `MatterServerInfo`, `MatterException`, `MatterErrorCode`, `MatterCommissioningFailureReason`, `MatterOnboardingPayload`, `MatterDiscoveryCapabilities` and `MatterThreadCredentialSummary` live in `Namotion.Matter`; `MatterControllerEvent`, its six event records and `MatterEventTimestampType` in `Namotion.Matter.Events`; `MatterValue`, `MatterValueKind`, `IMatterPayload`, `IMatterValueWriter` and `MatterPayload` in `Namotion.Matter.Values`; and `MatterServerController`, `MatterServerOptions` and `MatterSocketUrl` in `Namotion.Matter.Server`. `ConnectAsync` takes `ws://host:5580/ws`, `wss://...` or `unix:///path/to/socket` with the socket's absolute path, optional `MatterServerOptions` and an optional logger; its XML documentation lists the exceptions it throws. A `unix` URL that is not `unix:///absolute/path` throws `ArgumentException`, and so does any `unix` URL on Windows, where matterjs-server does not run: connect with `ws://host:5580/ws` there. `MatterSocketUrl.TryGetPath` reads the socket path of a URL.

| Option | Default | Meaning |
|---|---|---|
| `ConnectTimeout` | 30 seconds | How long connecting may take, from opening the WebSocket until the server has sent its information |
| `RequestTimeout` | 60 seconds | How long a request other than commissioning waits for its answer, and how long sending any request may take. It is above the server's own response timeout for a device |
| `MaxMessageSize` | 64 MB | The largest message accepted from the server, in bytes, at most `Array.MaxLength` |
| `KeepAliveInterval` | 30 seconds | How often the connection sends a WebSocket ping |
| `KeepAliveTimeout` | 30 seconds | How long the connection waits for the answer to a ping before it treats the connection as lost |
| `TimeProvider` | `TimeProvider.System` | The clock of `ConnectTimeout` and `RequestTimeout`; the keep-alive always runs on the system clock |

Every timeout must be positive and at most 4294967294 milliseconds (about 49.7 days) and `MaxMessageSize` positive; anything else throws `ArgumentOutOfRangeException`. A null `TimeProvider` throws `ArgumentNullException`.

A connection is not reopened. When it is lost, also when the server announces its shutdown, `Events` completes with the error and every pending and later request fails with a `WebSocketException` whose `InnerException` is that error. Connect again and call `StartListeningAsync` for the current state. After `DisposeAsync`, `Events` completes without an error and requests throw `ObjectDisposedException`.

`StartListeningAsync` returns every commissioned node with all attribute values, keyed by `AttributePath` (`endpoint/cluster/attribute`), and the parent of each endpoint whose parent the server knows in `EndpointParents`. A node without `endpoint_parents`, which every server with schema version 14 or newer sends, cannot be read: an event with it is skipped like any event that cannot be read, and a snapshot with it fails `StartListeningAsync`. The server subscribes to every node, so the snapshot plus the events always hold the current values; there is no explicit read. It can be called once per connection: a second call throws `InvalidOperationException`. A call that fails, for example with a `TimeoutException`, an `OperationCanceledException` or a `MatterException`, closes the connection, because the server may still send the snapshot and then events that must not be applied without it: `Events` completes with the error that closed the connection, as described above, so connect again. Events arrive in order on a single-reader channel. The channel is unbounded, so keep reading it:

| Event | Meaning |
|---|---|
| `MatterNodeAddedEvent` | A node was commissioned or imported |
| `MatterNodeUpdatedEvent` | A node's structure (such as an added or removed endpoint), availability or attribute set changed; it replaces the previous node |
| `MatterNodeRemovedEvent` | A node was removed |
| `MatterAttributeUpdatedEvent` | An attribute value changed; a null value also means the attribute was removed |
| `MatterNodeEventReceivedEvent` | A node reported a Matter event, such as a button press; `TimestampType` (`DeviceUptime`, `Epoch` or `ServerTime`) names the clock of `Timestamp` |
| `MatterServerInfoUpdatedEvent` | Credentials or other server information changed |

`RefreshNodeAsync(nodeId)` delivers a node's current attributes as a `MatterNodeUpdatedEvent` in `Events`, so a consumer applies it like any other event. It is for where the server does not resend unchanged attributes, such as a bridged device that becomes reachable again. It throws `InvalidOperationException` until `StartListeningAsync` has completed, because a node delivered before the snapshot would be followed by the older snapshot.

Node IDs of groups (0xFFFFFFFFFFFF0000 and above) are not supported: a method taking a node ID throws `ArgumentOutOfRangeException` for one.

## Values

Received values are `MatterValue`: check `Kind` (`Null`, `Boolean`, `Number`, `String`, `List` or `Struct`), then read with `GetBoolean`, `GetInt64`, `GetUInt64`, `GetDouble`, `GetString`, `GetBytes`, `GetList` or `TryGetField`. Structs in attribute values are keyed by field tag and structs in event data and command responses by field name, so `TryGetField(tag, name, out value)` takes both. `==` and `Equals` compare values by content; `GetHashCode` only hashes the kind, so a value is a poor dictionary key.

Sent values implement `IMatterPayload`, which writes itself to an `IMatterValueWriter`. `MatterPayload.Empty` is the payload of a command without fields and `MatterPayload.Create` wraps a delegate. A payload writes exactly one value, names each struct field, closes every struct and list it opens with the matching end and nests at most 64 levels; a malformed payload throws `ArgumentException` before anything is sent:

```csharp
await controller.InvokeAsync(nodeId, new CommandPath(endpoint, 8, 4), "moveToLevelWithOnOff", MatterPayload.Create(writer =>
{
    writer.WriteStartStruct();
    writer.WriteFieldName(0, "level");
    writer.WriteUInt64(128);
    writer.WriteFieldName(1, "transitionTime");
    writer.WriteUInt64(10);
    writer.WriteEndStruct();
}));
```

Command and field names are lower camel case, as matter.js spells them; the generated cluster types below carry them. `InvokeAsync` returns the command response, or a null `MatterValue` for a command without response. Attributes are written with `WriteAttributeAsync(nodeId, path, payload)`. matterjs-server keys the struct fields of a written attribute value by tag and those of a command payload by name, which is why `WriteFieldName` takes both. An entry of a fabric-scoped list, such as the access control list, leaves out its `FabricIndex` field (tag 254) or names the controller's own fabric; otherwise the server refuses the whole write.

## Cluster Types

`Namotion.Matter.Clusters` holds one static class per cluster of the Matter 1.6.1 data model, generated from the model of matter.js, the library matterjs-server runs. Each class has the cluster `Id`, the `Revision` it was generated from, a `[Flags]` `Feature` enum of the FeatureMap bits, `Attributes`, `Commands` and `Events` with the IDs, `CommandNames` with the wire names of the commands (the requests the server takes and the responses nodes send), and the cluster's enums, bitmaps, structs and payload classes:

```csharp
await controller.InvokeAsync(
    nodeId,
    new CommandPath(endpoint, LevelControl.Id, LevelControl.Commands.MoveToLevelWithOnOff),
    LevelControl.CommandNames.MoveToLevelWithOnOff,
    new LevelControl.MoveToLevelRequest { Level = 128, TransitionTime = 10, OptionsMask = 0, OptionsOverride = 0 });

var deviceTypes = node.Attributes[new AttributePath(1, Descriptor.Id, Descriptor.Attributes.DeviceTypeList)]
    .GetList(Descriptor.DeviceTypeStruct.Read);
```

- Structs have `Read(MatterValue)` and `Write(IMatterValueWriter)`. Command payloads (`...Request`) only write, command responses (such as `Groups.AddGroupResponse`, which shares command ID 0 with `Groups.AddGroup`) and event payloads (`...Event`) only read. A command or event without fields has no payload class; send `MatterPayload.Empty`. Structs, responses and event payloads have a `ToString` for the debugger and the subject browser: culture-invariant text in unscaled specification units, such as `{ValveState: Open, ValveLevel: 50}`, without the absent fields. Strings are quoted, bytes show their length only, such as `[16 bytes]`, and flags with an unnamed bit show as a number.
- A field that is always present is a `required` property. A field that is either optional or nullable is a `T?`: writing leaves an unset optional field out and writes null for a nullable mandatory one. A field that is both optional and nullable is an `Optional<T?>` (`Namotion.Matter.Values`), so that absent and null differ: `Optional<T>.Absent`, also the default, leaves the field out and a present null writes null, so `new ValveConfigurationAndControl.OpenRequest { OpenDuration = null }` opens the valve indefinitely while `OpenDuration = Optional<TimeSpan?>.Absent` takes the default duration. Write `Absent` rather than `default` where the target type is not spelled out: in `useDefault ? default : duration` with a `TimeSpan?` duration, `default` is a null `TimeSpan?` and becomes a present null. Reading gives `Absent` for a field the value leaves out; matterjs-server leaves an absent field out of its JSON and sends null only for a null value. The `FabricIndex` field of a fabric-scoped struct is optional, because the node fills it in.
- Reading throws `FormatException` for a mandatory field that cannot be null and is missing or null, and for a number its type cannot hold (such as 300 for a `byte`, or a bitmap value above its `uint`). It throws `InvalidOperationException` for a scalar or list field whose value has another JSON kind, such as text where a number or list belongs. A value that is not a struct where a struct belongs reads as a struct without fields: it throws `FormatException` when the struct has a mandatory field that cannot be null, and otherwise reads with every field null or absent. A missing mandatory nullable field reads as null without throwing, as does a missing optional field. Reading keeps enum values the class does not name.
- Values keep the specification's units (0.01 °C for `temperature`, 1/100 % for `percent100ths`). Integers map to the C# type of their size, octet strings to `byte[]`, lists to `IReadOnlyList<T>`, and the time points `epoch-s`, `epoch-us` (counted from the Matter epoch, 2000-01-01T00:00:00Z) and `posix-ms` (counted from the Unix epoch) to `DateTimeOffset`. A time the specification defines as local wall-clock time (the `localTimes` of `src/HomeBlaze/Namotion.Matter.Generator/overrides.json`) counts from 2000-01-01T00:00:00 of the node's clock and maps to a `DateTime` of kind `Unspecified` (`MatterValue.GetLocalEpochSeconds` and `GetLocalEpochMicroseconds`). Writing one takes the `DateTime` as it is, without time zone conversion, and throws `ArgumentException` for kind `Utc` or `Local`. Durations map to `TimeSpan`: `elapsed-s` and the integers whose specification text defines a count of whole seconds, such as `ValveConfigurationAndControl.OpenRequest.OpenDuration` and the `Offset` of Time Synchronization's `TimeZoneStruct` (the `types` of `overrides.json`, which also corrects a few declared types, such as `PushAvStreamTransport.TransportOptionsStruct.ExpiryTime`, a time-to-live the model types as `epoch-s`). Overridden attributes, such as `OccupancySensing.HoldTime`, have the overridden type only in the generator's model, for code generated from it; the cluster classes expose attribute IDs, whose summary names the Matter type and unit ("uint16 seconds"), and a raw attribute value reads with `TimeSpan.FromSeconds` and the getter of that integer type, or `GetElapsedSeconds` for a 32-bit count. `MatterTime` holds the conversions the generated types use. Writing a time or duration throws `ArgumentOutOfRangeException` for a value outside the wire type (a time before 2000-01-01, or before 1970-01-01 for `posix-ms`, an `epoch-s` after 2136, a duration outside the field's integer range) and `ArgumentException` for a fraction of the wire unit (a second, microsecond or millisecond), instead of rounding. Some `epoch-s` fields use 0 to mean "none" or "now", which reads as 2000-01-01T00:00:00Z, such as `ServiceArea.EstimatedEndTime`, Energy EVSE's `ChargingEnabledUntil` and `DischargingEnabledUntil`, `CommodityTariff.StartDate` and the `StartTime` of Media Playback's `StateChanged` event. Named enums are `int`-based; bitmaps are `[Flags]` enums of `uint`, or of `ulong` for a `map64`, where a member spanning several bits is a mask.
- Clusters that derive from a base cluster (the `...Mode` clusters from Mode Base, RVC and Oven Operational State from Operational State, the ten `...ConcentrationMeasurement` clusters, the `...Monitoring` clusters) reuse the types of the base class, such as `ConcentrationMeasurement.MeasurementUnitEnum`. A derived cluster declares its own type where it changes it, such as `RvcOperationalState.ErrorStateEnum` and the structs that use it.
- `Globals` holds the IDs of the global attributes (`FeatureMap`, `ClusterRevision`, `AttributeList`, `AcceptedCommandList`, `GeneratedCommandList`) and the global types clusters use. `DeviceTypes` holds the device type IDs.
- C# names are matter.js's names with an upper case first letter (`IcdManagement`, `ErrorStateId`); a name starting with a digit gets an underscore (`_12Hr`).

### Regenerating

`Namotion.Matter.Generator` generates the types from `src/HomeBlaze/Namotion.Matter.Generator/DataModel/matterjs-model.json`, an export of matter.js's `@matter/model` package, and the output is checked in. Generating needs only .NET:

```bash
dotnet run --project src/HomeBlaze/Namotion.Matter.Generator -- src/HomeBlaze/Namotion.Matter/Clusters
```

The export comes from the matter.js version the integration tests run, which `src/HomeBlaze/Namotion.Matter.Testing/Integration/node/package.json` pins together with matterjs-server. To move to a new matterjs-server, update both packages there and refresh the export with Node:

```bash
npm install --save-exact --prefix src/HomeBlaze/Namotion.Matter.Testing/Integration/node matter-server@<version> @matter/main@<version it uses>
node src/HomeBlaze/Namotion.Matter.Testing/Integration/node/export-model.mjs src/HomeBlaze/Namotion.Matter.Generator/DataModel/matterjs-model.json
dotnet run --project src/HomeBlaze/Namotion.Matter.Generator -- src/HomeBlaze/Namotion.Matter/Clusters
```

Then update the version in `DataModel/NOTICE`, review the diff of the export and of the generated files, and run the unit and integration tests. [Namotion.Matter.Generator](../Namotion.Matter.Generator/README.md) describes the tests that guard the export and the generated files, why the types come from matter.js, and how to switch to another source.

## Commissioning

```csharp
var payloads = await controller.ParseOnboardingPayloadAsync(code);
var node = await controller.CommissionAsync(code, networkOnly: true);
```

`code` is the manual pairing code, 11 or 21 digits, or the `MT:` QR payload. A device that is already on the IP network (for example one shared from another ecosystem through its pairing code) commissions with `networkOnly: true`. A new Wi-Fi or Thread device commissions over Bluetooth, which needs a Bluetooth adapter on the server and the network credentials, set beforehand with `SetWifiCredentialsAsync` or `SetThreadDatasetAsync` (the hex operational dataset). Credentials are stored by the server and never returned; `GetThreadCredentialsAsync` lists the stored Thread networks without their keys. Commissioning uses the entry `MatterThreadCredentialSummary.DefaultId`, which is always listed, and `MatterServerInfo.WifiCredentialsSet` and `ThreadCredentialsSet` say whether the default Wi-Fi and Thread entries are set. `SetThreadDatasetAsync(dataset, id)` stores a Thread dataset in a named entry instead, replacing an entry with that ID, and `CommissionAsync(code, networkOnly, threadDatasetId)` commissions a Thread device with it; the server rejects an unknown ID before it searches for the device. IDs are compared ignoring case, `default` names the default entry, and the server rejects the IDs it reserves. A named entry leaves the default one and `ThreadCredentialsSet` unchanged. The server cannot name the network of a Thread dataset it cannot decode.

Commissioning has no timeout; canceling stops waiting, and a node that still gets commissioned arrives as `MatterNodeAddedEvent`. A failure throws `MatterException` with `CommissioningFailureReason`, such as `PasscodeMismatch` or `NotDiscovered`.

`RemoveNodeAsync` decommissions a node.

## Errors and Timeouts

A failed request throws `MatterException` with `ErrorCode` and, when a device answered, `Status` and `ClusterStatus`. A write the device rejects throws with the status it answered. A server answer the client cannot read, also one that is not valid JSON or nests deeper than 64 levels, also throws `MatterException`, with the read error as `InnerException`, when its `message_id` can be read; a message without a readable `message_id` is skipped. Requests other than commissioning time out after `RequestTimeout` with `TimeoutException`. A timed invoke takes a `timedRequestTimeout` from 1 to 65535 milliseconds, which some commands such as door lock commands require; anything else throws `ArgumentOutOfRangeException`, and null sends the command without a timed request. Canceling the token of `ConnectAsync` or of a request throws `OperationCanceledException` that carries that token. Canceling a request stops waiting for its answer but does not interrupt a send already in progress: a request whose send is blocked, for example because the server stopped reading, throws `TimeoutException` and closes the connection once the send takes longer than `RequestTimeout`. Requests can run concurrently.

## Design Decisions

### matterjs-server instead of a native .NET Matter stack

No usable .NET implementation of Matter exists: MatterDotNet is AGPL-3.0 and inactive since February 2025, MatterNet is stale, and the Apple bindings run on Apple platforms only. Writing one means TLV, the reliable messaging protocol over UDP, SPAKE2+ (P-256 point arithmetic, which .NET does not expose), Sigma sessions, Matter certificates, device attestation, the interaction model and Bluetooth commissioning, which is months of security-sensitive work. Open-source home automation hubs run matter.js out of process instead, and matterjs-server is the one maintained for that purpose.

### An API in Matter terms

`IMatterController`, `MatterValue` and `IMatterValueWriter` describe Matter, not the server's JSON. A native backend could replace the WebSocket backend later without breaking consumers, and a later library that exposes devices to other ecosystems can build on the same types.

### Ordered delivery of the snapshot and the events

Events enter one channel in the order their frames arrive, and the consumer applies them one by one after the `StartListeningAsync` snapshot. The server sends the snapshot before any event, so the buffered events follow it. This is correct because attribute events carry absolute values: an event sent after the snapshot was taken is either already contained in it, so applying it again changes nothing, or newer. It only holds for the first snapshot of a connection, which is why `StartListeningAsync` runs once and a call that fails closes the connection: a second snapshot could be older than events already buffered. A node that `RefreshNodeAsync` delivers does not break this: its response bypasses the server's event queue, but the server builds queued attribute updates and node snapshots only when it sends them, so a frame that arrives after such a node never carries an older value.

### No reflection

Text frames are reassembled into pooled buffers and parsed with `JsonDocument` in place; a binary frame fails the connection with `InvalidDataException`. Everything an event or snapshot keeps, including each `MatterValue`, is cloned out of the buffer, and node IDs, event numbers and timestamps are read as 64-bit integers, which keeps them exact. Messages are written with `Utf8JsonWriter`, without reflection-based serialization, so the library works with Native AOT.
