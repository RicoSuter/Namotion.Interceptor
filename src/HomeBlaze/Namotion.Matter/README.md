# Namotion.Matter

The `Namotion.Matter` library controls Matter devices from .NET. It talks to the [Open Home Foundation Matter Server](https://github.com/matter-js/matterjs-server) (matterjs-server, based on matter.js), which owns the Matter fabric, commissioning (also over Bluetooth), secure sessions, subscriptions, OTA updates and the Thread dataset. The library exposes the server through `IMatterController`, an API in Matter terms that does not depend on the server's JSON shapes.

Dependencies: [Microsoft.Extensions.Logging.Abstractions](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions) (MIT). matterjs-server is a separate process (Apache-2.0).

## Running the Server

matterjs-server needs host networking for IPv6 link-local addresses and mDNS. Its WebSocket API has no authentication, so it should listen on a Unix socket or on a trusted network only:

```bash
docker run -d --name matterjs-server --restart=unless-stopped --network=host \
  -v ./matter:/data ghcr.io/matter-js/matterjs-server:stable \
  --listen-address /data/matter.sock
```

The server must speak API schema version 14 or newer, which is matterjs-server 1.6 or newer.

## Connecting

```csharp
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

`MatterServerController` and `MatterSocketUrl` live in `Namotion.Matter.Server`, everything else in `Namotion.Matter`. `ConnectAsync` takes `ws://host:5580/ws`, `wss://...` or `unix:///path/to/socket` (`unix:///C:/path/to/socket` for a Windows path; `MatterSocketUrl.FromPath` creates it from a path), optional `MatterServerOptions` and an optional logger; its XML documentation lists the exceptions it throws.

| Option | Default | Meaning |
|---|---|---|
| `ConnectTimeout` | 30 seconds | How long connecting may take, from opening the WebSocket until the server has sent its information |
| `RequestTimeout` | 60 seconds | How long a request other than commissioning waits for its answer, and how long sending any request may take. It is above the server's own response timeout for a device |
| `MaxMessageSize` | 64 MB | The largest message accepted from the server, in bytes |
| `KeepAliveInterval` | 30 seconds | How often the connection sends a WebSocket ping |
| `KeepAliveTimeout` | 30 seconds | How long the connection waits for the answer to a ping before it treats the connection as lost |

A connection is not reopened. When it is lost, also when the server announces its shutdown, `Events` completes with the error and every pending and later request fails with a `WebSocketException` whose `InnerException` is that error. Connect again and call `StartListeningAsync` for the current state. After `DisposeAsync`, `Events` completes without an error and requests throw `ObjectDisposedException`.

`StartListeningAsync` returns every commissioned node with all attribute values, keyed by `AttributePath` (`endpoint/cluster/attribute`), and the parent of each endpoint in `EndpointParents`. The server subscribes to every node, so the snapshot plus the events always hold the current values; there is no explicit read. Events arrive in order on a single-reader channel. The channel is unbounded, so keep reading it:

| Event | Meaning |
|---|---|
| `MatterNodeAddedEvent` | A node was commissioned or imported |
| `MatterNodeUpdatedEvent` | A node's structure (such as an added or removed endpoint), availability or attribute set changed; it replaces the previous node |
| `MatterNodeRemovedEvent` | A node was removed |
| `MatterAttributeUpdatedEvent` | An attribute value changed; a null value also means the attribute was removed |
| `MatterNodeEventReceivedEvent` | A node reported a Matter event, such as a button press; `TimestampType` (`DeviceUptime`, `Epoch` or `ServerTime`) names the clock of `Timestamp` |
| `MatterServerInfoUpdatedEvent` | Credentials or other server information changed |

`RefreshNodeAsync(nodeId)` delivers a node's current attributes as a `MatterNodeUpdatedEvent` in `Events`, so a consumer applies it like any other event. It is for where the server does not resend unchanged attributes, such as a bridged device that becomes reachable again.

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

Command and field names are lower camel case, as matter.js spells them; the generated cluster types below carry them. `InvokeAsync` returns the command response, or a null `MatterValue` for a command without response. Attributes are written with `WriteAttributeAsync(nodeId, path, payload)`.

## Cluster Types

`Namotion.Matter.Clusters` holds one static class per cluster of the Matter 1.6.1 data model, generated from the model of matter.js, the library matterjs-server runs. Each class has the cluster `Id`, the `Revision` it was generated from, a `[Flags]` `Feature` enum of the FeatureMap bits, `Attributes`, `Commands` and `Events` with the IDs, `CommandNames` with the command names the server takes, and the cluster's enums, bitmaps, structs and payload classes:

```csharp
await controller.InvokeAsync(
    nodeId,
    new CommandPath(endpoint, LevelControl.Id, LevelControl.Commands.MoveToLevelWithOnOff),
    LevelControl.CommandNames.MoveToLevelWithOnOff,
    new LevelControl.MoveToLevelRequest { Level = 128, TransitionTime = 10, OptionsMask = 0, OptionsOverride = 0 });

var deviceTypes = node.Attributes[new AttributePath(1, Descriptor.Id, Descriptor.Attributes.DeviceTypeList)]
    .GetList(Descriptor.DeviceTypeStruct.Read);
```

- Structs have `Read(MatterValue)` and `Write(IMatterValueWriter)`. Command payloads (`...Request`) only write, command responses (such as `Groups.AddGroupResponse`, which shares command ID 0 with `Groups.AddGroup`) and event payloads (`...Event`) only read. A command or event without fields has no payload class; send `MatterPayload.Empty`.
- A field that is always present is a `required` property. A field that is optional or can be null is nullable: writing leaves an unset optional field out and writes null for a mandatory one. Reading throws `FormatException` when a mandatory field is missing or null, and keeps enum values the class does not name. The `FabricIndex` field of a fabric-scoped struct is optional, because the node fills it in.
- Values keep the specification's units (0.01 °C for `temperature`, 1/100 % for `percent100ths`). Integers map to the C# type of their size, octet strings to `byte[]`, lists to `IReadOnlyList<T>`, and the time points `epoch-s`, `epoch-us` (counted from the Matter epoch, 2000-01-01T00:00:00Z) and `posix-ms` (counted from the Unix epoch) to `DateTimeOffset`. Named enums are `int`-based; bitmaps are `[Flags]` enums of `uint` (`ulong` with a bit above 31), where a member spanning several bits is a mask. `MatterTime` converts between `DateTimeOffset` and these counts, for code that writes such a value itself.
- Clusters that derive from a base cluster (the `...Mode` clusters from Mode Base, RVC and Oven Operational State from Operational State, the ten `...ConcentrationMeasurement` clusters, the `...Monitoring` clusters) reuse the types of the base class, such as `ConcentrationMeasurement.MeasurementUnitEnum`. A derived cluster declares its own type where it changes it, such as `RvcOperationalState.ErrorStateEnum` and the structs that use it.
- `Globals` holds the IDs of the global attributes (`FeatureMap`, `ClusterRevision`, `AttributeList`, `AcceptedCommandList`, `GeneratedCommandList`) and the global types clusters use. `DeviceTypes` holds the device type IDs.
- C# names are matter.js's names with an upper case first letter (`IcdManagement`, `ErrorStateId`); a name starting with a digit gets an underscore (`_12Hr`). The camera and WebRTC clusters are not generated.

### Regenerating

`Namotion.Matter.Generator` generates the types from `src/HomeBlaze/Namotion.Matter.Generator/DataModel/matterjs-model.json`, an export of matter.js's `@matter/model` package, and the output is checked in. Generating needs only .NET:

```bash
dotnet run --project src/HomeBlaze/Namotion.Matter.Generator -- src/HomeBlaze/Namotion.Matter/Clusters
```

The export comes from the matter.js version the integration tests run, which `src/HomeBlaze/Namotion.Matter.Tests/Integration/node/package.json` pins together with matterjs-server. To move to a new matterjs-server, update both packages there and refresh the export with Node:

```bash
npm install --save-exact --prefix src/HomeBlaze/Namotion.Matter.Tests/Integration/node matter-server@<version> @matter/main@<version it uses>
node src/HomeBlaze/Namotion.Matter.Tests/Integration/node/export-model.mjs src/HomeBlaze/Namotion.Matter.Generator/DataModel/matterjs-model.json
dotnet run --project src/HomeBlaze/Namotion.Matter.Generator -- src/HomeBlaze/Namotion.Matter/Clusters
```

Then update the version in `DataModel/NOTICE`, review the diff of the export and of the generated files, and run the unit and integration tests. [Namotion.Matter.Generator](../Namotion.Matter.Generator/README.md) describes the tests that guard the export and the generated files, why the types come from matter.js, and how to switch to another source.

## Commissioning

```csharp
var payloads = await controller.ParseOnboardingPayloadAsync(code);
var node = await controller.CommissionAsync(code, networkOnly: true);
```

`code` is the 11-digit manual pairing code or the `MT:` QR payload. A device that is already on the IP network (for example one shared from another ecosystem through its pairing code) commissions with `networkOnly: true`. A new Wi-Fi or Thread device commissions over Bluetooth, which needs a Bluetooth adapter on the server and the network credentials, set beforehand with `SetWifiCredentialsAsync` or `SetThreadDatasetAsync` (the hex operational dataset). Credentials are stored by the server and never returned; `GetThreadCredentialsAsync` lists the stored Thread networks without their keys. Commissioning uses the entry `MatterThreadCredentialSummary.DefaultId`, which is always listed, and `MatterServerInfo.WifiCredentialsSet` and `ThreadCredentialsSet` say whether the default Wi-Fi and Thread entries are set. `SetThreadDatasetAsync(dataset, id)` stores a Thread dataset in a named entry instead, replacing an entry with that ID, and `CommissionAsync(code, networkOnly, threadDatasetId)` commissions a Thread device with it; the server rejects an unknown ID before it searches for the device. IDs are compared ignoring case, `default` names the default entry, and the server rejects the IDs it reserves. A named entry leaves the default one and `ThreadCredentialsSet` unchanged. The server cannot name the network of a Thread dataset it cannot decode.

Commissioning has no timeout; canceling stops waiting, and a node that still gets commissioned arrives as `MatterNodeAddedEvent`. A failure throws `MatterException` with `CommissioningFailureReason`, such as `PasscodeMismatch` or `NotDiscovered`.

`RemoveNodeAsync` decommissions a node.

## Errors and Timeouts

A failed request throws `MatterException` with `ErrorCode` and, when a device answered, `Status` and `ClusterStatus`. A write the device rejects throws with the status it answered. A server answer the client cannot read also throws `MatterException`, with the read error as `InnerException`. Requests other than commissioning time out after `RequestTimeout` with `TimeoutException`. A timed invoke takes a `timedRequestTimeout` from 0 to 65535 milliseconds, which some commands such as door lock commands require; anything else throws `ArgumentOutOfRangeException`. Canceling a request's token throws `OperationCanceledException`. Requests can run concurrently.

## Design Decisions

### matterjs-server instead of a native .NET Matter stack

No usable .NET implementation of Matter exists: MatterDotNet is AGPL-3.0 and inactive since February 2025, MatterNet is stale, and the Apple bindings run on Apple platforms only. Writing one means TLV, the reliable messaging protocol over UDP, SPAKE2+ (P-256 point arithmetic, which .NET does not expose), Sigma sessions, Matter certificates, device attestation, the interaction model and Bluetooth commissioning, which is months of security-sensitive work. Open-source home automation hubs run matter.js out of process instead, and matterjs-server is the one maintained for that purpose.

### An API in Matter terms

`IMatterController`, `MatterValue` and `IMatterValueWriter` describe Matter, not the server's JSON. A native backend could replace the WebSocket backend later without breaking consumers, and a later library that exposes devices to other ecosystems can build on the same types.

### Ordered delivery of the snapshot and the events

Events enter one channel in the order their frames arrive, and the consumer applies them one by one after the `StartListeningAsync` snapshot. The server sends the snapshot before any event, so the buffered events follow it. This is correct because attribute events carry absolute values: an event sent after the snapshot was taken is either already contained in it, so applying it again changes nothing, or newer. The same holds for a node that `RefreshNodeAsync` delivers: its response bypasses the server's event queue, but the server builds queued attribute updates and node snapshots only when it sends them, so a frame that arrives after a snapshot never carries an older value.

### No reflection

Frames are reassembled into pooled buffers and parsed with `JsonDocument` in place. Everything an event or snapshot keeps, including each `MatterValue`, is cloned out of the buffer, and node IDs, event numbers and timestamps are read as 64-bit integers, which keeps them exact. Messages are written with `Utf8JsonWriter`, without reflection-based serialization, so the library works with Native AOT.
