---
title: Matter Controller
navTitle: Matter
status: Planned
---

# Matter Controller

## Goal

HomeBlaze controls Matter devices (Wi-Fi, Ethernet and Thread) and, in a later sub-project, exposes its own subjects as Matter devices to Apple Home, Google Home and Alexa. This plan covers the first sub-project, the controller.

| Sub-project | Content | Status |
|---|---|---|
| 1. Controller | Commission and control Matter devices from HomeBlaze | This plan |
| 2. Bridge | Expose HomeBlaze subjects as Matter bridged devices | Later, own plan |
| Native backend | A C# Matter stack behind the same protocol API | Possible later spike |

The controller ships in four pull requests:

| Pull request | Content |
|---|---|
| 1. Protocol library | `Namotion.Matter` with the WebSocket backend, `Namotion.Matter.Tests`, `docs/matter.md` |
| 2. Code generator | `Namotion.Matter.Generator`, the vendored export of the matter.js model and the generated protocol types |
| 3a. Device library | `Namotion.Devices.Matter` with its subject generator, tests, the `matter` compose profile, the optional Aspire container and `Docs/devices/Matter.md` |
| 3b. Device user interface | `Namotion.Devices.Matter.HomeBlaze` with the controller widget, edit component and page (nodes, raw cluster values, Add device, credentials) |
| 4. Thread | The `thread` compose profile, `ThreadBorderRouterUrl`, Thread network creation and dataset sync, and the Thread part of the documentation |

## Decisions

- **No native C# Matter stack for now.** No usable .NET implementation exists (MatterDotNet is AGPL-3.0 and inactive since February 2025, MatterNet is stale, the Apple bindings run on Apple platforms only). Writing one means TLV, the reliable messaging protocol over UDP, SPAKE2+ (P-256 point arithmetic, which .NET does not expose), Sigma sessions, Matter certificates, device attestation, the interaction model and BLE commissioning: months of security-sensitive work. Every open-source hub (Home Assistant, openHAB, ioBroker) runs matter.js out of process instead.
- **matterjs-server as a sidecar.** The Open Home Foundation's matterjs-server (Apache-2.0, based on matter.js) is the Matter controller of Home Assistant. It owns the fabric, commissioning (also over BLE), sessions, subscriptions, OTA and the Thread dataset, and offers a JSON WebSocket API.
- **No interceptor connector.** A connector with attribute mapping, like Modbus, pays off when users model their own subjects. Matter's data model is standardized, so generated models cover it completely and the connector's only user would be the generated code. A generic "expose any subject as a Matter device" connector may make sense in the bridge sub-project and is decided there.
- **A public, backend-neutral protocol library.** `Namotion.Matter` has an API in Matter terms (`IMatterController`, `MatterValue`, `IMatterValueWriter`), so a native backend can replace the WebSocket backend later without breaking consumers, and the bridge sub-project can build on it. This is a deliberate choice of the maintainer.
- **Device classes own the mapped values, raw clusters stay readable by path.** The reasons, the alternatives and the subject decisions that follow from them (one light class per device type, the endpoint tree, the operation lists, clusters keyed by ID, no discovery) are recorded in the [Design Decisions](../devices/Matter.md#design-decisions) of the device documentation.

## Projects

| Project | Location | Content | Depends on |
|---|---|---|---|
| `Namotion.Matter` | `src/` | Public protocol API, generated protocol types, matterjs-server backend | nothing of this repository |
| `Namotion.Matter.Generator` | `src/` | Console tool and data model loader generating the protocol types from the vendored export of the matter.js model; output is checked in | |
| `Namotion.Matter.Tests` | `src/` | Protocol, value decoding and generator tests | |
| `Namotion.Devices.Matter` | `src/HomeBlaze/` | Controller, node and device subjects, generated cluster subjects, HomeBlaze interface mapping | `Namotion.Matter`, `HomeBlaze.Abstractions` |
| `Namotion.Devices.Matter.Generator` | `src/HomeBlaze/` | Console tool generating the cluster subjects with the parser of `Namotion.Matter.Generator`; output is checked in | `Namotion.Matter.Generator` |
| `Namotion.Devices.Matter.HomeBlaze` | `src/HomeBlaze/` | Widget, Edit and Page components | `Namotion.Devices.Matter`, `HomeBlaze.Components.Abstractions` |
| `Namotion.Devices.Matter.Tests` | `src/HomeBlaze/` | Reconciliation, mapping, command, event and subject generator tests | |

The cluster subjects carry HomeBlaze attributes (`[State]`, `[Operation]`), so their generator lives in `src/HomeBlaze`: code outside `src/HomeBlaze` never references HomeBlaze.

All projects reference `SonarAnalyzer.CSharp`, are added to `src/Namotion.Interceptor.slnx`, and the subject and UI assemblies are referenced in `HomeBlaze.csproj` and registered in `Program.cs`.

```
HomeBlaze process                                       matterjs-server container (host network)
┌────────────────────────────────────────────┐          ┌────────────────────────────┐
│ Namotion.Devices.Matter(.HomeBlaze)        │          │ fabric, commissioning,     │   IPv6 / BLE
│   MatterController → Nodes → Devices       │          │ sessions, subscriptions,   │──► Wi-Fi / Ethernet devices
│             │ uses                         │  ws/JSON │ OTA, Thread dataset        │──► Thread border router ──► Thread devices
│ Namotion.Matter: IMatterController ────────┼─────────►│ (matter.js)                │
└────────────────────────────────────────────┘          └────────────────────────────┘
```

## Protocol Library (`Namotion.Matter`)

`IMatterController` is the public API. Node IDs are `ulong`, endpoint numbers `ushort`, cluster, attribute, command and event IDs `uint`, and `AttributePath`, `CommandPath` and `EventPath` combine them:

- Connection, server information (version, Bluetooth, whether Wi-Fi credentials and a Thread dataset are set) and a snapshot of all nodes with their attributes and endpoint structure.
- Events: server information updated, node added, updated and removed, attribute changed, Matter event received (node, endpoint, cluster, event ID, event number, priority, timestamp, payload). `server_shutdown` ends the connection like a server close, and `Events` completes with an error.
- `WriteAttributeAsync` and `InvokeAsync`. There is no explicit read: the server subscribes to every node, so the node snapshot and attribute events always hold the current values.
- `CommissionAsync(code, networkOnly, threadDatasetId)`, `ParseOnboardingPayloadAsync(code)`, `SetWifiCredentialsAsync`, `SetThreadDatasetAsync(dataset, id)`, `GetCredentialsAsync` (summaries without secrets), `RemoveNodeAsync`.
- Pull request 3 adds `RefreshNodeAsync`, which requests a node and delivers it as a `MatterNodeUpdatedEvent` in the event channel at the position the response arrived, so the consumer applies it in order with the other events; it returns no node, so the node cannot be applied twice. It also makes `MatterTime` public, which the generated subjects use to write time attributes. Pull request 4 adds the credential summaries.

Values cross the boundary as an opaque `MatterValue`, which generated code decodes into the C# type of the attribute, field or event. The WebSocket backend fills it from JSON; a native backend would fill it from TLV. JSON shapes do not appear in the public API. Outgoing values (command payloads, attribute writes) are written through a backend-neutral `IMatterValueWriter`.

`MatterServerController` implements the API over the matterjs-server WebSocket:

- `ServerUrl` is either `unix:///path/to/socket` (through a connect callback on `ClientWebSocket` that opens a `UnixDomainSocketEndPoint`) or `ws://host:5580/ws`.
- **Requests.** Requests carry a `message_id` and are matched to responses through pending `TaskCompletionSource`s created with `RunContinuationsAsynchronously`, so callers run requests concurrently and no continuation runs on the receive loop. Requests time out after 60 seconds, longer than the server's own response timeout of at least 35 seconds over TCP and BLE. Commissioning has no client timeout: the server ends it itself (by default after 3 minutes without finding the device).
- **Ordered delivery.** Events, and from pull request 3 the `get_node` results of `RefreshNodeAsync` as `MatterNodeUpdatedEvent`, enter one ordered channel in the order their frames arrive, and the consumer applies them one by one after the `start_listening` snapshot. The server sends the `start_listening` result before any event, so its snapshot comes first and the buffered events follow. This is correct because attribute events carry absolute values: an event sent after the snapshot was taken is either already contained in it, so applying it again changes nothing, or newer. The same holds for a later `get_node` result: responses bypass the server's event queue, but the server builds queued attribute updates and node snapshots only when it sends them, so a frame that arrives after a snapshot never carries an older value.
- **Schema.** The `server_info` message sent on connect is checked. The minimum `schema_version` is 14 (`endpoint_parents`, commissioning `reason`, `parse_onboarding_payload`), and the server's `min_supported_schema_version` must not exceed the schema version the library implements; otherwise the connect fails with a message naming the versions. `server_info_updated` updates the server information.
- **Errors.** Error responses throw `MatterException` with the error code, the Matter status and cluster status when present, and the commissioning `reason`. A write the device rejects comes back as a successful response with a per-endpoint `Status`; `WriteAttributeAsync` throws `MatterException` with that status when any entry is not 0.
- **Buffers.** Frames are reassembled into pooled buffers and parsed with `JsonDocument`, which reads the buffer in place. Everything an event or snapshot keeps, including each `MatterValue`, is cloned out of the buffer, so values stay valid. Node IDs, event numbers and timestamps are read as 64-bit integers, which keeps them exact.
- Messages are written with `Utf8JsonWriter`, without reflection-based serialization, for Native AOT.

Wi-Fi passwords and Thread datasets are passed through to matterjs-server, which stores them. HomeBlaze never persists them.

The public API is snapshot-tested with `VerifyChecksTests.PublicApi`.

## Code Generation

**Source.** The Matter model of matter.js (`@matter/model`, Apache-2.0, Matter 1.6.1), at the version the pinned matterjs-server runs, exported to JSON and vendored in `Namotion.Matter.Generator` with its LICENSE and a NOTICE. A new matterjs-server version means refreshing the export and regenerating. The reasons, the rejected sources and how to switch are in [Matter Code Generation](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/design/matter-code-generation.md).

**Tools.** Both generators are run manually and their output is checked in, following `Namotion.Devices.SunSpec.Generator`. An `overrides.json` holds naming fixes, exclusions (camera and WebRTC clusters at first); the operation lists live in `operations.json` of `Namotion.Devices.Matter.Generator`.

**Output of `Namotion.Matter.Generator` into `Namotion.Matter`:**

- One static class per cluster (`OnOff`, `LevelControl`, ...) with `Id`, attribute, command and event IDs, a `[Flags] Feature` enum, enums, bitmaps, structs, command payload classes and event payload classes (sealed classes rather than records, see the design document).
- `DeviceTypes` with the device type IDs.
- Wire names: command, field and event names are the matter.js property names (`moveToLevelWithOnOff`), taken from the model, and an integration test checks them against the server.

**Output of `Namotion.Devices.Matter.Generator` into `Namotion.Devices.Matter`:**

```csharp
[InterceptorSubject]
public partial class OnOffCluster : MatterCluster      // base: global attributes
{
    public partial bool? OnOff { get; internal set; }
    public partial OnOff.StartUpOnOffEnum? StartUpOnOff { get; internal set; }

    internal override void ApplyAttribute(uint attributeId, MatterValue value) { switch (attributeId) { ... } }

    [Operation] public Task OnAsync(CancellationToken cancellationToken = default) => ...;
    public Task SetStartUpOnOffAsync(OnOff.StartUpOnOffEnum? value, CancellationToken cancellationToken = default) => ...;
}
```

- Properties are nullable, in raw specification units, with `internal set`. `null` means not supported, not reported or unavailable.
- Every raw property, including the global attributes in the `MatterCluster` base, is a tracked partial property without `[State]`, see [Design Decisions](../devices/Matter.md#design-decisions).
- Commands are methods, writable attributes get `Set...Async` methods. Setters are not intercepted, because a Matter write is a network round trip that can fail.
- `[Operation]` is generated on request commands that answer with a status and whose fields the operation dialog can enter, titled with the humanized command name, following the deny and confirm lists of [Design Decisions](../devices/Matter.md#design-decisions). Integers up to 16 bits widen to `int` and `uint32` to `long`, converted back with a range check. A bitmap parameter is required, except for the fields that the `optionalBitmaps` list of `operations.json` names (the `OnOffControl` of On with timed off and the `OptionsMask` and `OptionsOverride` of the Level Control and Color Control commands): left empty, they send no flags, because the operation dialog offers one flag at a time. The generator fails on an entry that is not a mandatory bitmap field of an operation. A command with a field of another type also gets an overload that takes the payload class.
- Clusters with events get one record per event deriving from `MatterEvent : DeviceEvent`, which wraps the event payload record of `Namotion.Matter`. The cluster subject implements `IObservable<T>` for each, so automation can trigger on any Matter event with typed filter fields. One `Subject<MatterEvent>` per cluster, created thread-safely on the first subscription, feeds the typed observables.
- All clusters except the excluded ones are generated; the selection happens at the device class level. Manufacturer-specific clusters are not exposed in v1 (issue #1061).

## Subject Model

```
MatterController                      IHubDevice, IMonitoredService, IConnectionState, BackgroundService
 └─ Nodes: Dictionary<ulong, MatterNode>          key: node ID
     MatterNode                       IDeviceInfo (BasicInformation on endpoint 0), IConnectionState
      ├─ Clusters: Dictionary<uint, MatterCluster> key: cluster ID; raw clusters of endpoint 0
      └─ Devices: Dictionary<ushort, MatterDevice>   key: endpoint number; top-level devices
          MatterDevice                base class and fallback for unmapped device types
           ├─ Clusters: Dictionary<uint, MatterCluster>   key: cluster ID; generated raw cluster subjects
           └─ Parts: Dictionary<ushort, MatterDevice>       key: endpoint number; recursive
```

Keys use the protocol's types (node IDs `ulong`, endpoint numbers `ushort`, cluster IDs `uint`), see [Design Decisions](../devices/Matter.md#design-decisions); the path resolver supports these key types.

The device classes, their device types and interfaces are listed in [the device documentation](../devices/Matter.md#subjects). How a node's endpoints become devices and parts, and why there is one light class per device type, is in [Design Decisions](../devices/Matter.md#design-decisions).

**Mapping.** Device classes compute the HomeBlaze interfaces as `[Derived]` properties over the raw cluster subjects ([Design Decisions](../devices/Matter.md#design-decisions)). Interface methods call generated cluster commands. A capability whose cluster or feature is missing reads `null`, and its controller method throws `NotSupportedException`. The title rule is in [the device documentation](../devices/Matter.md#subjects).

| Interface property | Matter attribute | Conversion |
|---|---|---|
| `ITemperatureSensor.Temperature` (°C) | TemperatureMeasurement.MeasuredValue (int16, 0.01 °C) | value / 100 |
| `IHumiditySensor.Humidity` (`Percent`, a 0 to 1 fraction) | RelativeHumidityMeasurement.MeasuredValue (uint16, 0.01 %) | value / 10000 |
| `ILightSensor.Illuminance` (lux) | IlluminanceMeasurement.MeasuredValue (uint16, logarithmic) | 10^((value - 1) / 10000); 0 (too low to measure) gives 0 |
| `IPresenceSensor.IsPresent` | OccupancySensing.Occupancy (bitmap) | bit 0 |
| `IDoorSensor.DoorState` | BooleanState.StateValue | `true` is `Closed`, `false` is `Open` |
| `ISwitchState.IsOn` | OnOff.OnOff | as is; `TurnOn`/`TurnOff` send `On`/`Off` |
| `IBrightnessState.Brightness` (0 to 1) | LevelControl.CurrentLevel (1 to 254) | value / 254; `SetBrightness(0)` sends `Off`, otherwise `MoveToLevelWithOnOff` with the level clamped to MinLevel and MaxLevel |
| `IColorTemperatureState.ColorTemperature` (0 warm to 1 cool) | ColorControl.ColorTemperatureMireds | (max - value) / (max - min) over ColorTempPhysicalMinMireds and ColorTempPhysicalMaxMireds, clamped; `null` unless ColorMode is color temperature; the setter sends `MoveToColorTemperature` with max - fraction × (max - min) |
| `IColorState.Color` (`#RRGGBB`) | ColorControl, by ColorMode | Hue/saturation mode: CurrentHue × 360 / 254 (EnhancedCurrentHue × 360 / 65536 in enhanced mode) and CurrentSaturation / 254, as HSV with full value; XY mode: CurrentX and CurrentY / 65536 as CIE xy with Y = 1, through sRGB (D65) scaled to the largest channel; `null` in color temperature mode. The setter converts back and sends `MoveToColor` when the XY feature is present, otherwise `MoveToHueAndSaturation`. Brightness stays with LevelControl. |

`MatterButton` translates Switch cluster events into `ButtonState` and publishes a `ButtonEvent` for each:

| Switch event | `ButtonState` |
|---|---|
| InitialPress | `Down` |
| LongPress | `Repeat` |
| ShortRelease | `Release` |
| LongRelease | `LongRelease` |
| MultiPressComplete | `Release`, only on a switch without the MomentarySwitchRelease feature, which sends no ShortRelease |
| MultiPressOngoing | none |

The press count of a multi-press stays available as the raw `MultiPressComplete` event of the Switch cluster.

**Configuration.** Only `MatterController` has configuration: `ServerUrl` (default `unix:///data/Matter/Server/matter.sock`), `RetryInterval` and, from pull request 4, the optional `ThreadBorderRouterUrl` (the REST API of an OpenThread Border Router, see Thread). Nodes and devices are runtime state with `internal set`, rebuilt from the server on every connect; the HomeBlaze JSON holds only the controller.

**Operations.** On the controller: `CommissionDevice(code)`. On a node: `Remove`, with `Purpose = OperationPurpose.Delete` and `RequiresConfirmation = true`. On a device whose endpoint has the Identify cluster: `Identify`. Wi-Fi credentials and the Thread dataset are set only on the controller page, never through an operation, so they reach neither the generic operation dialog nor MCP.

Generated cluster operations follow the deny and confirm lists in `operations.json` of `Namotion.Devices.Matter.Generator`, see [Design Decisions](../devices/Matter.md#design-decisions); the generator fails on an entry that names nothing.

**Extending to further device types** (locks, window coverings, electrical energy measurement) is a device class and a priority entry. `IDoorLock`, `IRollerShutter` and `IPowerMeter` exist; thermostats need a new interface in `HomeBlaze.Abstractions`.

## Runtime Behavior

- **Connect loop.** `MatterController` connects, checks the schema version, sends `start_listening`, reconciles the subject tree with the returned nodes and then applies the buffered events in arrival order (see Ordered delivery). Existing subjects are updated in place, attributes missing from a node snapshot become `null`, and removed subjects are detached and disposed.
- **Threading.** One consumer applies the ordered channel, so subject updates never race each other. Requests from the UI and automation run concurrently through the protocol library.
- **Availability.** A node follows the server's `available` flag; a bridged device also follows its Reachable attribute. While a node or a bridged device is unavailable, its raw readings are `null`, and with them the device readings (Readings Are Null Until Observed). A node that becomes available again arrives in a `node_updated` with all attributes. The server does not resend unchanged attributes when a bridged device becomes reachable again, so the controller then requests the node with `get_node` and applies the snapshot at its arrival position. Descriptor, BasicInformation and BridgedDeviceBasicInformation keep their values while unavailable, so names, identity and Reachable stay; attribute updates of other clusters of an unavailable node or device are not applied.
- **Disconnect.** `Status`, `StatusMessage` and `IsConnected` are set, all nodes report disconnected, all readings become `null`, and the controller retries after `RetryInterval`. A reconnect reconciles the full node list again. `server_shutdown` closes the connection and starts the retry.
- **Event timestamps.** `node_event.timestamp` is used as `Timestamp` only for `timestamp_type` 1 (epoch milliseconds). Type 0 is milliseconds since the device started, and type 2 is the server's time, so for both the receive time is used.
- **Lost events.** Under backpressure the server drops the oldest queued `node_event`s, and it closes the connection when structural events overflow, which triggers a reconnect. The consumer therefore only applies values and never blocks on I/O.
- **Errors.** A failed command or write throws `MatterException`, which the operation reports. Unexpected messages are logged through `ILogger<T>` and never stop the loop.
- **Allocations.** A node dump is parsed once and attribute values are decoded directly into the subjects, without an intermediate DTO graph.

## User Interface

| Component | Type | Content |
|---|---|---|
| `MatterControllerWidget` | Widget | Connection status, server version, node count, whether Bluetooth, Wi-Fi credentials and a Thread dataset are available, and a link to the matterjs-server dashboard only when `ServerUrl` is a `ws://` URL (a Unix socket serves no dashboard to the browser) |
| `MatterControllerEditComponent` | Edit | `ServerUrl`, `RetryInterval` (and `ThreadBorderRouterUrl` from pull request 4), with local state and dirty tracking initialized in `OnInitialized` |
| `MatterControllerPage` | Page | Node list (name, vendor, product, availability, device count) with a node detail listing its devices, parts and the raw values of each cluster, Add device panel, credentials section |

There is no Setup component and no discovery, see [the design decision](../devices/Matter.md#no-discovery-and-no-setup-component). Nodes and devices use the generic interface-driven display, and their operations appear through `[Operation]`.

**Add device.**

1. The user pastes the `MT:` QR payload or the 11- or 21-digit manual code.
2. `parse_onboarding_payload` decodes it without contacting the device. A QR payload gives the vendor and product IDs and whether the device commissions over BLE, on the network or both. A manual code gives no vendor (the 21-digit form gives IDs) and no capabilities, so the panel says that the method is unknown.
3. The panel decides `networkOnly`: true when the server has no Bluetooth or the QR payload names only on-network commissioning. A QR payload that names only BLE needs Bluetooth on the server and Wi-Fi credentials or a Thread dataset; when one is missing, the panel says so, points to the credentials section and does not start. A QR payload that names neither, such as only the device's own Wi-Fi access point, cannot be commissioned by the server, and the panel says so and does not start.
4. Commissioning starts with `commission_with_code`. The server reports no progress, so the panel shows an indeterminate indicator until the response. Cancel only stops waiting: the server has no cancel command and keeps commissioning until it succeeds or gives up, and the panel says that the device can still appear.
5. On success the node arrives through `node_added`. On failure the server's `reason` is shown in plain words, see [the device documentation](../devices/Matter.md#adding-devices).

**Credentials.** Wi-Fi SSID and password and the Thread dataset (hex TLV) are write-only: they are sent to the server, and the page only shows whether each is set, from the server information. With `ThreadBorderRouterUrl` configured, the section shows the border router's state, network name, firmware version, the Matter server entry that holds its dataset and the problem, instead of the dataset field, and the header and the widget show its state.

## Thread

Thread devices are reachable over IPv6 through a Thread border router. Commissioning a new Thread device needs the network's active dataset, which commercial border routers (Apple, Google) do not hand out. With those, HomeBlaze can only control Thread devices that were paired there first and shared through a multi-admin pairing code. For commissioning its own Thread devices, HomeBlaze runs an OpenThread Border Router (OTBR) that it sets up itself.

- **Radio.** A USB Thread radio flashed with OpenThread RCP firmware first, such as the Home Assistant Connect ZBT-2 (460800 baud). The radio runs Thread only, not Zigbee at the same time. HomeBlaze does not flash it.
- **Border router.** The production image `openthread/border-router` (`openthread/otbr` is the test image of ot-br-posix) on the same host as matterjs-server: host networking, `NET_ADMIN`, `/dev/net/tun` and the radio's serial device. It is released monthly as `vYYYY.MM.0`, pinned by version and digest. Its REST API listens on a Unix socket, which it supports since v2026.11.0.
- **Network setup and dataset sync.** With `ThreadBorderRouterUrl` configured (`unix:///path`, `http://` or `https://`), `MatterController` checks the border router when it starts, when the Matter server connects, when the configuration is applied (which cancels a running check, whose result is then neither shown nor logged) and every 30 seconds, also after a failure. Both URLs are read together at the start and in each `ApplyConfigurationAsync` into an immutable session, which also holds the connection made with it. The connection loop and the checks use only sessions, never the properties, and the next apply ends the previous session, so a dataset never goes to the server of another applied configuration. The exception is two saves that overlap: the session can then combine a URL of each until the second one is applied. An unexpected error of the checks is logged with its type only and never ends the connection; an unexpected error of the connection loop is logged and shown as `Status = Error`. The checks read the border router's status without the Matter server, but create a network and pass a dataset on only while connected. Every request has a timeout of 10 seconds, uses no proxy, follows no redirect and accepts at most 16 KB.
  1. `GET /node/dataset/active` with `Accept: text/plain` returns the active dataset as hex TLVs, which must hold a network name, an extended PAN ID and a network key.
  2. On 204 (no network yet), and only when the server has no Thread network, `PUT /node/dataset/active` with `If-None-Match: *` and a JSON dataset of channel 15, a random PAN ID (never 0xFFFF) and the network name `HomeBlaze-` with the PAN ID in hex. The border router fills the network key, extended PAN ID, mesh-local prefix and PSKc with random values. 412 (there is a network now) and 409 (Thread is on) are not errors: step 1 reads the dataset again, and none after that is shown as a problem. `If-None-Match` is honored since v2026.09.0; with older versions, which ignore it, the protection against overwriting a network is not guaranteed. The server has a network when `thread_credentials_set` is true, when `get_all_credentials` lists a named entry, also one of HomeBlaze, or when its default entry has a name or an extended PAN ID. The controller asks directly before the `PUT` and creates nothing when the request fails, there is no connection, or the session no longer has the connection that answered. A network that another client sets between this answer and the `PUT`, a connection lost unnoticed, or a session replaced while the `PUT` is on its way cannot be excluded. The created network's dataset then goes into its own entry beside the other network; nothing is replaced.
  3. `PUT /node/state` with `"enable"` turns on only a network whose creation this controller sent, recognized by its name, also when the answer to the creation was lost. Any other network that is turned off is reported instead.
  4. The controller stores the dataset with `set_thread_dataset` in its own named entry, `homeblaze-thread-` and the extended PAN ID in lowercase hex, once per Matter server connection, when its hash changes, and when the entry is missing or names another extended PAN ID in the server's `get_all_credentials` summary. It overwrites its own entry when the hash changes, also after another client wrote into that ID. It never writes the `default` entry or an entry it did not create, and never removes an entry, so the entries of earlier networks stay, and nothing is created automatically again on that server. The summary alone does not show changed keys, and an extended PAN ID the server cannot decode does not count as different. The sync runs only with these checks, never on `server_info_updated`.
  5. Commissioning over Bluetooth passes the entry as `thread_dataset_id` while a border router URL is set, so it depends on a reachable border router whose dataset was stored. Until the entry was written on the current connection, a code that also names the network and a manual code are commissioned on the network only. A code that names only Bluetooth is refused while the server's default entry holds a dataset, with the border router's problem when there is one, because a Thread device would join the default entry's network; without a default dataset it is commissioned without an entry, which a Wi-Fi device does not need. Without a border router URL, commissioning names no entry and the server uses its default entry.
- **Who wins.** While the URL is set, the border router's dataset wins and `SetThreadDatasetAsync` throws. When the border router has no network but the server has any, in its default or a named entry, nothing is created or sent, because devices can be in that network and the server's entry can be the last copy of its keys, which the server never returns.
- **Secrets.** The dataset is kept only during a check, its hash only in memory. No message, log entry, exception, state or configuration value contains anything the border router sent except the network name and the firmware version, nor the server's error text for `set_thread_dataset`, which could quote the dataset.
- **Status.** `ThreadState`, `ThreadNetworkName`, `ThreadFirmware` (`GET /node/coprocessor/version`, null on 404 and on an error, which is shown but does not keep the dataset from being sent), `ThreadDatasetId` and `ThreadProblem` are null while unknown. When the border router cannot be reached, the problem says what to check, including the stick's firmware, which HomeBlaze cannot check itself. A lost connection to the Matter server is not shown as a Thread problem. The log gets each problem once, not on every check, and says that a problem is solved only after a check that also reached the Matter server. A changed border router URL clears the status at once.
- **Host network.** The effects on the host, the forwarding settings for NetworkManager, systemd-networkd and the kernel, and the trade-offs are described once in the [device documentation](../devices/Matter.md#effects-on-the-host). `accept_ra=2` applies only where the kernel handles router advertisements: NetworkManager handles them itself and sets `accept_ra` to 0. Forwarding is not changed by default, because traffic between matterjs-server and a border router on the same host is not forwarded. This is derived from how the kernel routes and is part of the hardware checks.

## Deployment

- **Docker Compose.** An opt-in `matter` profile runs `ghcr.io/matter-js/matterjs-server`, pinned by version and digest, with `network_mode: host` (needed for IPv6 link-local addresses and mDNS), `read_only`, and its storage in `./data/Matter/Server` mounted at `/data`; `data/Matter` holds one folder per container of the controller. It listens only on a Unix socket, set with the `LISTEN_ADDRESS=/data/matter.sock` environment variable rather than `--listen-address`, because the image's health check reads the variable. The socket lies in the storage folder, which the `homeblaze` service already sees as `/data/Matter/Server/matter.sock` through its `./data` mount, so no unauthenticated port is opened on the network. The server runs as uid 1000, so the documentation and the compose comment tell the user to create the folder first (`sudo install -d -m 700 -o 1000 -g 1000 data/Matter/Server`); the mount sets `create_host_path: false`, so compose refuses to start the server without the folder instead of creating it owned by root. `DEFAULT_FABRIC_LABEL` is set to `HomeBlaze`, which other ecosystems show as the controller's name. Bluetooth (`BLUETOOTH_ADAPTER=0`, `NOBLE_BINDINGS=dbus` and the D-Bus mount) is commented out, like the GPIO lines.
- **Thread profile.** An opt-in `thread` profile runs `openthread/border-router`, pinned by version and digest. `THREAD_RADIO` (the stick's `/dev/serial/by-id/...` path) and `THREAD_INTERFACE` (the LAN interface) come from `.env`; without them, the service does not start and says which one is missing, and the other services are not affected. Its storage is `./data/Matter/Thread`, mounted at `/data` with `create_host_path: false`, so the documentation creates it first (`sudo install -d -m 700 data/Matter/Thread`). `OT_REST_LISTEN_ADDR=/data/otbr.sock` makes its REST API listen on a Unix socket there, which only root can open and which `homeblaze` sees as `/data/Matter/Thread/otbr.sock`, so no subnet is pinned and no port is opened. Each container mounts only its own folder, so the Matter server cannot reach the border router's files. Before it starts the image's `/init`, the entrypoint checks the interface, makes root the owner of the data folder and the only one with access, lets the service of the web interface (port 8080, no login) only wait, and replaces `iptables` with `/bin/false`, which keeps the image's broad IPv4 rules off the host. The reasons and the alternatives are in [Design Decisions](../devices/Matter.md#design-decisions).
- **Aspire AppHost.** An optional matterjs-server container behind an `AppHost:Matter` flag, with host networking (Linux only) and `LISTEN_ADDRESS=127.0.0.1`; the developer sets the controller's `ServerUrl` to `ws://localhost:5580/ws`. There is no border router, see [Design Decisions](../devices/Matter.md#the-border-router-runs-only-with-compose).
- **Trust model.** The matterjs-server WebSocket and the OTBR REST API have no authentication, and whoever reaches the socket controls the fabric. The documentation states that a `ws://` port, when used, must stay on a trusted network.

## Testing

**Unit tests** (default run):

- `Namotion.Matter.Tests`: the WebSocket protocol against an in-memory fake server (request matching, timeouts, ordered delivery of a snapshot followed by buffered events, error mapping including rejected write statuses, schema check in both directions, node IDs up to the largest operational node ID (group node IDs are rejected), the Unix socket connect path), `MatterValue` decoding for every generated type shape (integers, nullables, enums, bitmaps, structs, lists, octet strings), and generator tests from model snippets to C#, including the version pin between the vendored model and the integration tests.
- `Namotion.Devices.Matter.Tests`: replayed server messages through the fake server: reconciliation in place, the endpoint tree rules (Aggregator, bridged multi-sensor with parts, a bridged Aggregator, composed power strip, the matterjs-server bridge, nested aggregator and Zigbee/DALI bridge fixtures, a Hue Bridge fixture recorded with the Hue Bridge verification (a follow-up after pull request 3a), a dump without `endpoint_parents`), device class selection, every row of the conversion and button tables, readings becoming `null` and coming back on availability changes, event timestamps by type, `device_command` payloads, the operation deny and confirm lists, and the subject generator.
- Unit tests of the Thread setup run against a fake border router over TCP and a Unix socket and a fake server: creation, an existing network, 412, 409, two controllers racing, a lost answer to the creation, a network that is turned off, a network known only to the server in its default or a named entry, a server that cannot be asked, configuration changes and lost connections at the decisive moments of a check, server errors, invalid answers, redirects, timeouts and unreachable border routers, changed keys, a changed or removed HomeBlaze entry, the entry passed when commissioning, codes that name the network, nothing or only Bluetooth while the entry is missing, with and without a default dataset, reconnects, removing the URL, failing subscribers and connection loops, that the default entry and other entries are never written, and no key in logs, problems, state or the saved configuration.

**Integration tests** (`Category=Integration`, run when the Matter code changes): a fixture starts matterjs-server and a matter.js virtual light through `npx` with pinned versions, commissions the light on the network with its QR code payload, whose full 12-bit discriminator keeps parallel runs apart, reads state, toggles it and observes the update, reads and writes an attribute, checks that the generated wire names are accepted, and removes the node. A random Thread dataset is set as a named entry and found in the credential summary while the default entry stays unset, commissioning with an unknown entry is rejected before any search, and the server's output must not contain the keys. The device library passes the network of a fake border router to the same server, in its own entry. `import_test_node` loads recorded dumps of real devices to check their structure end to end. `Namotion.Devices.Matter.Tests` commissions the virtual light through the controller subject and switches it through `MatterOnOffLight`.

**Manual verification** after pull request 3a, as a follow-up: commission a Philips Hue Bridge on a real host and check on/off, brightness, color and color temperature of its lights, behavior after a HomeBlaze reconnect and after a matterjs-server restart. With a Thread radio, the border router on the host network is checked in stages, each with its own rollback (plan of pull request 4): the host's firewall, routes and advertisements with the `thread` profile running and forwarding unchanged, then commissioning a Thread contact sensor over Bluetooth and checking that open and close reach HomeBlaze, also after the host restarts, and only if other controllers need it, forwarding. Creating, keeping and passing on the network was checked with the real radio and the pinned image in a container without network access.

## Documentation

- `docs/matter.md`: the `Namotion.Matter` library (API, backend, code generation), without application references.
- `Docs/devices/Matter.md`: the compose profile and the storage folder owned by uid 1000, commissioning with a Hue Bridge walkthrough, Wi-Fi and Thread credentials, Bluetooth, the Thread border router setup (radio firmware, `thread` profile, automatic network creation and dataset sync, effects on the host and how to remove everything), the trust model and troubleshooting. It ends with a "Design Decisions" section recording the HomeBlaze subject decisions with their alternatives (value ownership with the deferred diagnostic option, the endpoint tree rules, generated operations with deny and confirm lists, clusters keyed by ID, no discovery, and from pull request 4 automatic Thread setup), while library decisions live in `docs/design/`.
- `building-subjects.md`: a sentence that allows a device library to keep a protocol's raw values as tracked properties without `[State]` (pull request 3).
- `Data/Files/Devices/Matter.json`: a sample controller configuration.

## Out of Scope

- The bridge sub-project and a native C# backend.
- Device types beyond the table above (locks, window coverings, energy measurement, thermostats).
- Manufacturer-specific clusters, QR code scanning with the camera, an OTA update UI, a Thread topology view, group commands, ICD management, camera clusters and discovery.
