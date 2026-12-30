# Namotion.ZWave

A standalone .NET library that talks to a Z-Wave controller, such as a USB stick, through its Serial API. It reads the network from the controller, interviews the nodes, keeps what it learned in a node cache, sends commands with retries and wake-up handling, raises the reports the nodes send, and adds and removes nodes. The command classes are generated from the Z-Wave Alliance definitions, so every command is a typed record.

## Features

- Connection over a serial port or over TCP to a network bridge such as ser2net, or over any stream through `IZWaveTransport`
- Node list, protocol info, node status (alive, dead, asleep, awake) and Multi Channel endpoints
- Interview in stages that resumes where it stopped, with retries, and a node cache that skips it on the next connection
- One send queue per node: commands in order, retries, the wait for a report, and the wait for a sleeping node to wake up
- Typed APIs for 14 common command classes, and generated records for every command of more than 130 command classes
- Multi Channel, Multi Command, Supervision and CRC-16 encapsulation, with Supervision Reports sent automatically
- Wake-up destination and lifeline set up during the interview, both optional
- Embedded device database with names, descriptions, manuals and instructions for known products
- Adding nodes, removing nodes and removing failed nodes, with time limits checked against the 500 series programming guide where it has one
- Optional link diagnostics per node: the route, the neighbors, the signal strength and counts of transmissions, failures and received commands, read from the controller without radio traffic
- Events on one dispatch loop, so state changes and events arrive one at a time and in order
- No runtime code generation; the node cache and the device database use source-generated JSON serialization

## Installation

The library is not published as a NuGet package: its project sets `IsPackable` to false. Reference the project instead:

```xml
<ProjectReference Include="path/to/Namotion.ZWave/Namotion.ZWave.csproj" />
```

It targets `net10.0` and depends on `Microsoft.Extensions.Logging.Abstractions` and `System.IO.Ports`.

## Getting Started

The examples use the namespaces `Namotion.ZWave`, `Namotion.ZWave.Transport`, `Namotion.ZWave.CommandClasses`, `Namotion.ZWave.NodeCache` and `Namotion.ZWave.DeviceDatabase`. Later examples use `transport`, `controller`, `node` and `root` from the examples before them.

### Connect over a serial port

```csharp
await using var controller = await ZWaveController.ConnectAsync(
    new SerialTransport("/dev/serial/by-id/usb-0658_0200-if00"));

Console.WriteLine($"{controller.LibraryVersion}, node {controller.OwnNodeId} of {controller.Nodes.Count} nodes");
```

On Linux, prefer a `/dev/serial/by-id/` path: it stays the same, while `/dev/ttyACM0` can change when the stick is plugged in again. On Windows the port is a name such as `COM3`.

`ConnectAsync` reads the controller's version, identity, capabilities, node list and the protocol info of every node. The controller answers all of this from its memory, so nothing is sent to the nodes. Pass an `ILoggerFactory` as the third argument to get logs.

### Connect over TCP

```csharp
await using var controller = await ZWaveController.ConnectAsync(new TcpTransport("192.168.1.10", 4001));
```

`TcpTransport` connects to a bridge that forwards the controller's serial port, such as ser2net.

### List the nodes

```csharp
foreach (var node in controller.Nodes.Values.OrderBy(node => node.Id))
{
    var mode = node.ProtocolInfo.IsListening ? "listening" : node.ProtocolInfo.CanSleep ? "sleeping" : "frequently listening";
    Console.WriteLine($"Node {node.Id}: {mode}, {node.Status}, interview {node.InterviewStage}");
}
```

`Nodes` includes the controller's own node. Right after the connect, a node knows only its protocol info: its command classes and endpoints are known once the interview read them or the node cache restored them.

### Interview the nodes

```csharp
var options = new ZWaveControllerOptions
{
    NodeCache = new JsonFileNodeCache("zwave-cache"),
};

await using var controller = await ZWaveController.ConnectAsync(transport, options);

var node = controller.Nodes[20];
var interviewed = new TaskCompletionSource<ZWaveInterviewOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
controller.InterviewOutcomeChanged += (_, args) =>
{
    if (args.Node == node && args.Outcome is ZWaveInterviewOutcome.Complete or ZWaveInterviewOutcome.GivenUp)
    {
        interviewed.TrySetResult(args.Outcome);
    }
};

controller.StartInterview();
if (node.InterviewOutcome != ZWaveInterviewOutcome.Complete)
{
    Console.WriteLine($"Node {node.Id}: {await interviewed.Task}");
}
```

Subscribe to the events before `StartInterview`, as the interview raises them. A node that the node cache restored as complete is `Complete` from the connect on, without an event, which is why the example checks the outcome after starting.

### Read a value and send a command

```csharp
var root = controller.Nodes[20].Endpoints[0];
if (root.SwitchBinary.IsSupported)
{
    var report = await root.SwitchBinary.GetAsync();
    Console.WriteLine($"The switch is {(report.IsOn == true ? "on" : "off")}.");

    await root.SwitchBinary.SetAsync(true);
}
```

A Get completes with the node's report, and a command completes once the node acknowledged it.

### React to reports

```csharp
controller.CommandReceived += (_, args) =>
{
    var source = $"Node {args.Node.Id}, endpoint {args.Received.Endpoint}";
    switch (args.Received.Command)
    {
        case SwitchBinaryReport report:
            Console.WriteLine($"{source}: switch {(report.IsOn == true ? "on" : "off")}");
            break;
        case SensorMultilevelReport report:
            Console.WriteLine($"{source}: {report.SensorType} {report.Value} {report.ScaleDefinition?.Unit}");
            break;
        case MeterReport report:
            Console.WriteLine($"{source}: {report.MeterType} {report.Value} {report.ScaleDefinition?.Unit}");
            break;
        case NotificationReport report:
            Console.WriteLine($"{source}: {report.TypeDefinition?.Name} {report.EventDefinition?.Label}");
            break;
        case IZWaveValueReport report:
            foreach (var value in report.GetValues())
            {
                Console.WriteLine($"{source}: {report.Label} {value.Label} {value.Text ?? value.Number?.ToString()} {value.Unit}");
            }

            break;
        case UnknownCommand unknown:
            Console.WriteLine($"{source}: {unknown.CommandClass} 0x{unknown.Command:X2} not decoded ({unknown.Reason})");
            break;
    }
};

controller.NodeStatusChanged += (_, args) =>
    Console.WriteLine($"Node {args.Node.Id}: {args.PreviousStatus} -> {args.Status}");
```

`CommandReceived` is raised for every command a node sends, once per command of a frame, after the encapsulations were removed. That includes the reports that answer a Get. `ZWaveNode.CommandReceived` does the same for one node.

## Configuration

`ZWaveControllerOptions` is an immutable record passed to `ConnectAsync`. A timeout or attempt count that zwave-js also has defaults to its value. Every timeout must be positive and at most `uint.MaxValue - 1` milliseconds; an option out of range throws `ArgumentOutOfRangeException` before the transport is opened.

| Option | Default | Description and when to change it |
|---|---|---|
| `AcknowledgementTimeout` | 1600 ms | The wait for the controller's ACK of a frame, and for a write to complete; a write that takes longer fails the connection. Raise it for a slow network bridge. |
| `ResponseTimeout` | 10 s | The wait for the response to a request after its ACK. |
| `FrameDeliveryTimeout` | 1500 ms | How long a frame may take from its first to its last byte before the incomplete frame is dropped. |
| `MaximumSendAttempts` | 3 | How often a frame is written to the controller before the request fails, 1 to 10. |
| `CallbackTimeout` | 30 s | The wait for the callback of a request after its response, such as the transmit report of SendData; at least 10 s. A slow 500-series controller may need up to 65 s. |
| `SendDataAbortTimeout` | 20 s | When SendDataAbort is written for a SendData whose callback is missing; at least 5 s and at most `CallbackTimeout` minus 5 s. Change it together with `CallbackTimeout`. |
| `ReportTimeout` | 1 s | How long a Get waits for the node's report after the node acknowledged the Get. Raise it for nodes that answer slowly, for example over several repeaters. |
| `SendDataAttempts` | 3 | How often a command is sent to a node that does not acknowledge it, 1 to 5. Pings are sent once. |
| `SendToSleepDelay` | 250 ms | How long the queue of an awake sleeping node must be idle before Wake Up No More Information sends it back to sleep. |
| `InterviewAttempts` | 5 | How often a node's interview is attempted before it is given up until the next connection, 1 to 10. |
| `SetWakeUpDestination` | true | Whether the interview makes the controller the wake-up destination of a sleeping node. Turn it off when another controller manages the nodes. |
| `ConfigureLifeline` | true | Whether the interview adds the controller to the lifeline of a Z-Wave Plus node that misses it. Turn it off when another controller manages the nodes. |
| `ActiveNodeIds` | null | The nodes the controller sends frames to on its own; null for all. See [Active nodes](#active-nodes). |
| `ReadLinkDiagnostics` | false | Whether routes, neighbors, signal strength and transmission counts are read and kept per node. See [Link diagnostics](#link-diagnostics). |
| `StopNetworkManagementOnConnect` | false | Whether nodes can be added and removed, which needs a STOP at each connect. Leave it off in a program that must only read. |
| `NodeCache` | null | Where the static facts of the network are kept between connections; null interviews every node on every connection. |
| `NodeCacheSaveTimeout` | 10 s | How long `DisposeAsync` waits for the node cache saves before it cancels the one in progress and returns with a Warning. |
| `TimeProvider` | `TimeProvider.System` | The clock of every timeout and delay, for tests. |

## Main Concepts

### Connection and transports

One `ZWaveController` is one connection. When the connection fails, `Completion` faults with `ZWaveConnectionException` and the instance closes its transport by itself. To connect again, dispose the instance and create a new one with `ConnectAsync`. `DisposeAsync` returns once the transport is closed, so the serial port is free again, and once the last node cache save completed or `NodeCacheSaveTimeout` passed.

| Transport | Behavior |
|---|---|
| `SerialTransport(portName)` | 115200 baud, 8 data bits, no parity, 1 stop bit. Asserts DTR and RTS where the port has these lines. Waiting for data uses no CPU time, and unplugging the stick ends the connection. |
| `TcpTransport(host, port)` | A connect that does not complete within 10 s fails with a `TimeoutException`, which `ConnectAsync` reports as a `ZWaveConnectionException`. A bridge that stops answering without closing the connection ends it after about a minute, through TCP keepalive and, on Linux, `TCP_USER_TIMEOUT`. |
| Your own `IZWaveTransport` | `OpenAsync` returns a new stream that the controller owns and disposes. Override `ToString`, as the messages of `ZWaveConnectionException` name the transport by it. |

The controller ignores a node it lists but has no protocol info for, with a Warning. The log of the connect leaves out the home ID, but the Trace log of the raw bytes contains it.

### Nodes, endpoints and node status

`Nodes` is a snapshot by node ID (1 to 232). Within a connection, a node ID always means the same `ZWaveNode` object and a node is never removed; a node that is added shows in a new snapshot. A removed node or a reused node ID shows only in a new connection. The properties of a node read immutable snapshots, so they can be read from any thread.

`ZWaveNode` has the protocol info, the status, the interview stage and outcome, the identity from Manufacturer Specific (`ManufacturerId`, `ProductType`, `ProductId`), `FirmwareVersion`, `IsControllerInLifeline`, `DeviceDescription` and the endpoints. `Endpoints[0]` is the root device, followed by the Multi Channel endpoints in ascending index order (1 to 127). Each `ZWaveEndpoint` lists its supported and controlled command classes with their versions (0 until the interview queried the version) and the capability reports of its interview, such as the supported sensor types and scales.

| Status | Meaning |
|---|---|
| `Unknown` | A node that cannot sleep has not communicated since the connect. |
| `Alive` | The node communicated, or acknowledged the last command. |
| `Dead` | A node that cannot sleep acknowledged no attempt of the last command and sent nothing since. |
| `Asleep` | A sleeping node is not listening; commands wait until it wakes up. Sleeping nodes start in this status. |
| `Awake` | A sleeping node woke up and listens until it is sent back to sleep. |

A frame from a node that cannot sleep makes it alive. A sleeping node becomes awake on a wake-up signal: a Wake Up Notification, a node information frame or a Get it sends. A plain report from a sleeping node does not count, as it does not prove that the node listens. A frequently listening node (FLiRS) cannot sleep in this sense and is alive or dead.

### Interview

`StartInterview` interviews the active nodes: the listening and frequently listening nodes one at a time in node ID order, each sleeping node when it wakes up. A node added later is interviewed at once. Calling it again does nothing.

| Stage | What is known |
|---|---|
| `ProtocolInfo` | The protocol info the controller reported at the connect. |
| `NodeInfo` | The node's node information frame. A node that cannot sleep and is not known to be alive is pinged first. |
| `CommandClasses` | Manufacturer Specific, the command class versions, the Multi Channel endpoints, and the static part of each command class, such as supported types and scales, the wake-up interval and the lifeline. |
| `DeviceDatabase` | The device database was searched for the product. |
| `Complete` | The interview is complete. After it, the current values are read once per connection. |

Each attempt continues after the last completed stage. A failed attempt is retried after a delay of 5 s per attempt so far, at most 30 s, up to `InterviewAttempts` attempts. Then the node's outcome is `GivenUp` until the next connection or `ReinterviewAsync`. An attempt that fails while the node is dead stops the interview until the node is alive again, which then starts with fresh attempts.

`ZWaveNode.InterviewOutcome` says where the interview stands in this connection: `NotStarted`, `InProgress` (also while a listening node waits for its turn), `WaitingForNode` (a sleeping node until it wakes up, a dead node until it is alive), `Complete` or `GivenUp`. `InterviewStageChanged` and `InterviewOutcomeChanged` report each change.

`ZWaveNode.ReinterviewAsync` discards the node's facts and interviews it from the start, for example after a firmware update. `ZWaveNode.RefreshValuesAsync` reads the current values again, as the interview does once per connection: first the typed values of every endpoint, such as the switch levels, sensors and meters, then each supported setpoint and color component and the parameterless Gets of the other command classes whose reports carry values. Its XML docs give the details. Indicator, whose Get has an optional parameter, and Battery Health are not read.

### Interview gate

New interview attempts and automatic refreshes wait while an operation adds or removes a node, and the interviews of other nodes wait while the first interview of an added node has priority. That priority ends when the added node's interview is complete, waits for the node, was given up, or after 2 minutes. Requests that are being sent, your own commands and Supervision answers never wait for the gate.

### Active nodes

`ActiveNodeIds` limits what the controller sends on its own: the interview, the refresh of the current values, Supervision answers, Wake Up No More Information, the wake-up destination and the lifeline. Null means every node. Reports of the other nodes are still raised, and explicit calls such as `SendAsync` or `PingAsync` are not restricted. A node that `StartAddNodeAsync` adds is active until the connection ends, also when its ID is not in the set. `ConnectAsync` takes a snapshot of the set, so changing it afterwards has no effect. `ReinterviewAsync` and `RefreshValuesAsync` throw `InvalidOperationException` for a node that is not active, such as the controller's own node.

### Node cache

With a `NodeCache`, the connect restores each cached node whose protocol info equals the controller's, at its cached interview stage, so a complete node needs no interview and only its current values are read. A node whose protocol info changed is interviewed again.

`JsonFileNodeCache(directory)` stores each network as `<homeId>.json` with the home ID in 8 hexadecimal digits. A save writes a temporary file, flushes it to the disk and renames it over the old file, so a crash leaves the old or the new file. The file holds, per node, the interview stage, the protocol info and the endpoints with their command classes, versions and capability reports. It holds no readings. As the file name contains the home ID, treat the directory as identifying the network.

The interview saves once its results paused for 2 s, and at once when a node is complete, one save at a time. A cache that fails to load is ignored with a Warning: a broken file (`InvalidDataException`) is replaced by the next save, while after any other failure, such as a file that is locked for a moment, nothing is saved in that connection, so a good cache is not overwritten. A snapshot of another format version is ignored. Implement `IZWaveNodeCache` to store the snapshots elsewhere; its calls never overlap.

### Sending commands

Each node has one queue, and its requests are written one at a time in the order they were sent. Requests to different nodes share the controller, which runs one Serial API transaction at a time.

- **Retries:** a node that does not acknowledge a command gets up to `SendDataAttempts` attempts. A jammed channel (`ZWaveTransmitStatus.Fail`) is retried after 1 s. A SendData that the controller does not accept is tried up to 3 times, 500 ms apart.
- **Report wait:** a Get waits up to `ReportTimeout` after the node acknowledged it for the matching report, and the node's next request is written only after the report or the timeout. A report that the node sends on its own meanwhile answers the Get too. Pass a predicate to `GetAsync` when several reports of the type can match.
- **Dead nodes:** when a listening node acknowledged no attempt of a command or a ping, it becomes `Dead` and the requests queued for it so far fail with `ZWaveTransmitException` without being sent. Requests queued afterwards are sent, so a node that has power again can be reached.
- **Sleeping nodes:** a request to a node that is asleep waits until it wakes up, and only its cancellation token bounds that wait. When a sleeping node does not acknowledge, it is taken as asleep and the request waits for the next wake-up without counting the attempt. Once the queue of an awake node was idle for `SendToSleepDelay`, Wake Up No More Information sends it back to sleep, if the node is active, supports Wake Up, has a wake-up interval other than 0, and nothing keeps it awake, such as its interview.
- **Cancellation:** canceling a request that is still queued removes it; once written, the controller finishes it.
- **Routing:** commands are sent with acknowledgement, automatic routing and route exploration. `PingAsync` sends No Operation once with acknowledgement only, without a route search, and is written at once, outside the queue.

### Typed APIs and generated commands

Each endpoint has typed APIs for Basic, Binary Switch, Multilevel Switch, Manufacturer Specific, Version, Configuration, Wake Up, Binary Sensor, Multilevel Sensor, Meter, Notification, Sensor Alarm, Battery and Central Scene, such as `endpoint.SwitchMultilevel` or `endpoint.Meter`. They wrap `SendAsync` and `GetAsync` and don't check whether the endpoint supports the command class, so they can probe an endpoint; use `IsSupported` and `Version` to check. Some give the capability reports of the interview, such as `endpoint.Meter.Supported`.

Every other command is a generated record in `Namotion.ZWave.CommandClasses`, sent with `SendAsync` or read with `GetAsync`:

```csharp
var endpoint = controller.Nodes[30].Endpoints[2];

// A typed API: Multilevel Switch to 50 %, over 5 seconds where the endpoint's version supports a duration.
await endpoint.SwitchMultilevel.SetAsync(level: 50, duration: 5);

// A generated command, encoded in the version the endpoint reported.
await endpoint.SendAsync(new BasicSet { Value = 0 });

// A Get with a predicate, for when several reports of the type can arrive.
var temperature = await endpoint.GetAsync<SensorMultilevelReport>(
    new SensorMultilevelGet { SensorType = SensorMultilevelSensorType.Temperature, Scale = 0 },
    report => report.SensorType == SensorMultilevelSensorType.Temperature);
Console.WriteLine($"{temperature.Value} {temperature.ScaleDefinition?.Unit}");
```

A command is encoded in the version the endpoint reported for its command class. While that is not known, it is encoded in the latest version this library has definitions for (`ZWaveCommandClasses.GetLatestVersion`), whose added fields a node of an earlier version ignores. A command that the reported version lacks, or a value that does not fit its field, throws `ArgumentOutOfRangeException` before anything is queued.

A configuration parameter is a signed value of 1, 2 or 4 bytes; a manual's unsigned value above the signed range is entered minus 256, 65536 or 4294967296 for its size:

```csharp
await root.Configuration.SetAsync(parameter: 3, value: -56, size: 1);
var parameter = await root.Configuration.GetAsync(parameter: 3);
Console.WriteLine($"Parameter 3 is {parameter.Value}.");
```

The records implement `IZWaveCommand<TSelf>` with `TryDecode`, `CommandClassId`, `CommandId` and `MinimumVersion`, and `EncodePayload` writes the layout of a given version. `ZWaveCommandDecoder.Decode` never throws: a command without a definition, or one its definition rejects, becomes an `UnknownCommand` with the reason `Unknown`, `Malformed` or `Unsupported`. Some records have helpers, such as `Value` and `ScaleDefinition` on sensor and meter reports, `IsOn` and `CurrentLevel` on switch reports, `Level` and `IsLow` on Battery Report, `IsIdle` and `EventDefinition` on Notification Report, `ScaleDefinition` on the Thermostat Setpoint and Humidity Control Setpoint reports, `GetSupportedSetpointTypes` on their supported reports, `GetSupportedColorComponents` on Color Switch Supported Report, and `ConfigurationSet.Create`. `ZWaveSensorTypes`, `ZWaveMeterTypes` and `ZWaveNotificationTypes` list the types with their scales, units, states and events.

The records of the reports that carry readings implement `IZWaveValueReport`, so a consumer can show the values of a command class it has no typed support for. `Id` and `Label` name the report and `GetValues()` returns its labeled values, as the XML docs of `IZWaveValueReport` and `ZWaveReportValue` describe. The keys of a report are the fields that its Get names, or those that the overrides name.

Left out are the management, transport, network, credential, schedule, log and configuration command classes, Prepayment, Tariff and Rate Table Monitor, Basic Tariff Info and Thermostat Setback, whose values need hand-written support, every report with `_SUPPORTED_` in its name, the capability reports, the log reports (`_LOG_REPORT`, `_LOGGING_REPORT`), the configuration reports (`_CONFIGURATION_REPORT`, `_CONFIG_REPORT`), the Protection EC and Protection Timeout reports, and the reports without a value besides their keys. Fields named Duration, an encoded transition time, are no values.

### Multi Channel, Supervision and CRC-16

`ZWaveEncapsulation` removes the encapsulations of a received command, and its static methods can also be used on their own. Each received command is a `ZWaveReceivedCommand` with the endpoint it came from, the layers it came through (`ZWaveEncapsulationLayers`) and its Supervision session.

- **Multi Channel:** the interview finds the individual endpoints, with End Point Report and a Capability Report per endpoint from version 2, or with Multi Instance Report per command class for version 1. A request to an endpoint above 0 is wrapped in Multi Channel Command Encapsulation, or in the Multi Instance encapsulation for version 1. Multi Command encapsulation is unwrapped into one event per command.
- **Supervision:** a supervised command from an active node is answered with a Supervision Report before any event is raised: Success, No Support when a command of the session was not decoded or needs a feature this library lacks, or Fail when it was malformed. The answer goes to the controller ahead of the queued requests, in the encapsulations the Supervision Get came through. The library does not send supervised commands itself.
- **CRC-16:** the checksum (CRC-16-CCITT, polynomial 0x1021, start value 0x1D0F) of a received CRC-16 encapsulation is verified, and a wrong one makes the command an `UnknownCommand` with the reason `Malformed`. Outgoing commands are not wrapped in CRC-16, except a Supervision Report to a Supervision Get that came in CRC-16.

### Wake-up destination and lifeline

A sleeping node sends its Wake Up Notification only to its wake-up destination, and a node sends its reports on its own only to the members of its lifeline. With `SetWakeUpDestination`, when the destination is another node, the interview sets it to the controller with Wake Up Interval Set and the node's current interval, kept within the node's interval capabilities unless it is 0, and reads the interval again.

With `ConfigureLifeline`, the interview adds the controller to the lifeline, association group 1, of a Z-Wave Plus node that misses it: with Multi Channel Association when the root supports it, otherwise with Association. It never removes a member and leaves a full group unchanged. A node that is not Z-Wave Plus keeps its group 1, as it may control other nodes through it, and the interview only logs a Warning. A node that does not keep the controller gets the Set again in every connection. `ZWaveNode.IsControllerInLifeline` tells whether the lifeline holds the controller, or null when that is not known.

Both apply only to active nodes. Turn them off when another controller manages the nodes and their settings must stay as they are.

### Device database

The library embeds an index of the zwave-js device database, reduced to the identity of each product, its name and description, its manual and inclusion, exclusion, reset and wake-up instructions, and its comments. The interview's `DeviceDatabase` stage looks a node up by its manufacturer ID, product type, product ID and firmware version, and sets `ZWaveNode.DeviceDescription`; the controller's own node is looked up by the controller's identity at the connect.

```csharp
if (node.DeviceDescription is { } description)
{
    Console.WriteLine($"{description.Manufacturer} {description.Label}, manual: {description.ManualUrl}");
}

if (ZWaveDeviceDatabase.TryFind(0x0086, 0x0001, 0x005A, firmwareVersion: null, sdkVersion: null, out var stick))
{
    Console.WriteLine($"{stick.Manufacturer} {stick.Label}: {stick.Description}");
}
```

The index is loaded on the first call. It has no configuration parameter definitions.

### Link diagnostics

With `ReadLinkDiagnostics` on, `ZWaveNode.LinkStatistics` holds a `ZWaveLinkStatistics` snapshot per node, and is null for the controller's own node; with it off, nothing is sent or counted for it and `LinkStatistics` is null. Reading never sends a frame to a node: the route and the neighbors come from the controller's memory, so a sleeping node is not woken up.

- **Routes and neighbors:** GetPriorityRoute (0x92) and GetRoutingInfo (0x80) are read for every node at the connect, for a node added during the connection, and on demand through `ZWaveNode.ReadLinkDiagnosticsAsync`, which returns whether at least one of the two was read. The route is also read again after a command or ping with a counted transmit failure whose callback had no transmit report, requested before its task completes and merged into a read of the node that still waits. The reads use the lowest priority on the serial line and wait 1 s for the response once the controller acknowledged the request; a request the controller answers with a NAK or CAN gets the usual `MaximumSendAttempts` attempts. A function the controller does not list is never sent, and one that times out, is refused or answers something invalid is skipped for the rest of the connection; both are logged once per connection at Information.
- **Transmit reports:** when `StopNetworkManagementOnConnect` is on and the controller lists SerialApiSetup (0x0B) and its SetTxStatusReport subcommand, the connect enables them, and each SendData callback then carries the route actually used, the signal strength of the acknowledgment, the speed and the failed hop. A controller that lacks, refuses or ignores it (1 s) is logged once per connection and connects normally, with routes, neighbors and counts only. Without `StopNetworkManagementOnConnect`, nothing that changes what the controller does is sent, so the connect does not enable transmit reports; reports the controller already sends are still used.
- **Counts:** per connection, and not saved in the node cache. `TransmitCount` and `TransmitFailureCount` count per attempt, so a command acknowledged on the third attempt is one transmit and two transmit failures; a transmit failure is a `NoAck`, `Fail`, `NoRoute` or `NotIdle` attempt. `CommandFailureCount` counts per command of the node's queue and per ping, once all its attempts failed. `ResponseTimeoutCount` counts per Get that was acknowledged and got no report. `ReceivedCount` and `ReceiveErrorCount` count per received command, a malformed one also as a receive error. Pings and Supervision answers count as transmissions too; a ping that is not acknowledged also counts as a command failure, while a Supervision answer whose attempts all failed never does. For commands and pings, a `NoAck` of a node that can sleep is not counted when the node is presumed asleep, that is, any `NoAck` it did not follow with a frame. The exception is Wake Up No More Information: it is sent once, counts as a transmission whatever its status, so its `NoAck` is a transmit failure also when the node already fell asleep, and never counts as a command failure. So the failure counts of such a node mostly show that message, and `ResponseTimeoutCount` and the route say more about its link. A Supervision answer has no wake-up sequence to judge by, so its `NoAck` is not counted only when the node is already marked asleep. A SendData that the controller did not accept, a callback timeout and a command that is not sent because the node is presumed dead count nowhere.
- **Signal strength:** `SignalStrength` averages the RSSI of the acknowledgments (old value times 0.75 plus the new one times 0.25). It is the RSSI of the acknowledgment as the controller received it, so for a routed node it is the signal from the last repeater, not from the node. A report with RSSI 127 (not available) or 11 to 124, which no controller can receive as it measures at most +10 dBm, leaves the previous average, so `SignalStrength` is null only before any valid value. `ZWaveRssi.Dbm` is null for 126 (receiver saturated), 125 (no signal detected), 127 and 11 to 124, which are never given as dBm.
- **Route:** `ZWaveRoute` has the `Repeaters` and the `Speed`, so a route of a transmit report equals the same route read from the controller. `LastFailedHop` is the hop at which the last transmission with a transmit report failed, null when that report states none. A controller of the 500 series such as the Aeotec Z-Stick Gen5 (SDK 6.5x) lists 0x80 and 0x92 but not 0x0B, so it gives routes, neighbors and counts but no signal strength, and its route is the stored last working route, not the route of each transmission.
- **Staleness:** nothing is read on a timer, so the route and the neighbors can be old; `LastReadTime` says when one of them was last read. With transmit reports, the route also changes with each transmission, which does not move `LastReadTime`.

`ZWaveController.LinkStatisticsChanged` is raised on the dispatch loop when a node's statistics changed, at most once while an earlier raise is pending for that node.

### Network management

Adding and removing nodes needs `StopNetworkManagementOnConnect`. At each connect, the controller is then told to stop adding and removing before the node list is read, for at most 5 s, so that it never keeps waiting for a device after a program that could not stop it. Without the option, nothing that changes what the controller does is sent, and `NetworkManagementState` is `Unavailable`.

| `NetworkManagementState` | Meaning |
|---|---|
| `Unavailable` | The option is off, or the controller supports none of the operations. |
| `Ready` | An operation can be started. |
| `Running` | An operation runs; only one runs at a time. |
| `Blocked` | The controller did not confirm the last STOP, so it may still wait for a device. Only a later connection whose STOP is confirmed leaves this state; everything else works normally. |

`SupportsAddNode`, `SupportsRemoveNode` and `SupportsRemoveFailedNode` say whether the controller's firmware lists the functions. Each start first reads the node list and throws `InvalidOperationException` when it differs from the one the connection knows, for example after another program changed it; connect again then.

```csharp
if (controller.NetworkManagementState != ZWaveNetworkManagementState.Ready || !controller.SupportsAddNode)
{
    return;
}

ZWaveNetworkOperation operation;
try
{
    operation = await controller.StartAddNodeAsync(ZWaveNetworkOperation.DefaultWindow, onNodeIdAssigned: null);
}
catch (ZWaveNetworkOperationException exception)
{
    // The start may have reached the controller: wait until the operation settled.
    operation = exception.Operation;
}

operation.Changed += (_, _) => Console.WriteLine($"{operation.Step}, node {operation.NodeId}, until {operation.Deadline}");

var result = await operation.Completion;
if (result.Outcome == ZWaveNetworkOperationOutcome.Added && result.NodeId is { } nodeId)
{
    Console.WriteLine($"Added node {nodeId}, interview {controller.Nodes[nodeId].InterviewOutcome}");
}
```

- **`StartAddNodeAsync(window, onNodeIdAssigned)`** makes the controller wait for any device to add, without encryption, and returns once the controller is ready. The window is at most 60 s and also ends 60 s after the start request was sent. `onNodeIdAssigned` is called at most once with a node ID that was not in use, so that you can delete what you saved for an earlier node with that ID. It runs outside the dispatch loop; when it throws, or still runs 10 s after everything else is done, the node is not published and the outcome is `Unclear`. An added node is in `Nodes` before `NodeAdded` is raised, and its interview starts at once with priority. When the controller is the static update controller (SUC) and supports the route functions, the node also gets its route to the controller; for an always listening node, a failed first try is repeated once after the interview, in the same connection.
- **`StartRemoveNodeAsync(window)`** makes the controller wait for a device to remove, of this or any other network. `Nodes` does not change, so dispose the controller and connect again afterwards.
- **`StartRemoveFailedNodeAsync(nodeId)`** removes a node that does not answer any more. It checks the node list, pings the node once and asks the controller whether the node is on its failed list. The removal cannot be stopped, takes at most 125 s, and the commands queued meanwhile wait. Connect again afterwards. The device keeps its node ID and home ID, so reset it before it gets power again. After an `Unclear` outcome, wait `ZWaveNetworkOperation.FailedNodeRemovalTimeout` before the next operation, also in a new connection, as the controller may still remove the node.

A `ZWaveNetworkOperation` has its `Kind`, `Step` (`Starting`, `WaitingForDevice`, `DeviceFound`, `Finishing`, `CleaningUp`, `CheckingNodes`, `Completed`), `Deadline`, `NodeId` and `IsDeviceFound`, and raises `Changed`. Changes before you subscribe to `Changed`, such as those of the start, are not raised again, so read the properties after subscribing. `RequestStop` closes the window; once a device was found, the controller finishes with it. `Completion` never faults and completes with a `ZWaveNetworkOperationResult`: the `Outcome`, the `NodeId`, `IsController` for an added controller, and `IsStopConfirmed`.

| Outcome | Meaning |
|---|---|
| `Added` | The device was added under a new node ID, and its node is in `Nodes`. |
| `AlreadyInNetwork` | The controller reported a node ID that was already in use; nothing changed. |
| `Removed` | The node left the network; `Nodes` still has it until the next connection. |
| `ForeignDeviceReset` | The controller reset a device of another network; every node is still in this one. |
| `NoDevice` | No device was found, and nothing changed. |
| `NotRemoved` | The failed node answered or the controller could not remove it; nothing changed. |
| `Unclear` | Nothing is certain, for example because the node list could not be read or the connection ended. Only a new connection shows whether the network changed. |

`DisposeAsync` during an operation ends it without waiting for a device that was already found, and sends a STOP first when the controller may still wait for a device, for at most 5 s.

#### Time limits

Every limit runs on the options' `TimeProvider`. Some were checked against version 13 of INS13954, the programming guide of the 500 series, in the sections given; the guide may not match every library version exactly. The others are not in the guide.

| Limit | Value | Source |
|---|---|---|
| Ready after the start was acknowledged | 10 s | Confirmed for adding (4.4.1.3.1). Removing uses the same, as the 200 ms of the guide (4.4.22.3.1) is too short for USB and network bridges. |
| Window for a device | 60 s, also the default | Confirmed (4.4.1.3.2, 4.4.22.3.2) |
| Assigned node ID after the device was found | 60 s | Confirmed, as recommended (4.4.1.2.3) |
| Protocol done after the assigned node ID | 76 s, plus 217 ms per listening node and 3517 ms per frequently listening node, plus 732 ms per node for a controller | Confirmed (4.4.1.3.3, Table 19) |
| Removal from the found device until done | 14 s | Confirmed, as required (4.4.22.3.3) |
| Answer to a STOP with a callback ID | 30 s | Not in the guide: the default callback timeout of zwave-js |
| ACK of the STOP of an operation, with its repetitions | 60 s | Not in the guide: our choice |
| Both STOPs of a connect | 5 s | Not in the guide: our choice |
| STOP of a disposal | 5 s | Not in the guide: our choice |
| Removal of a failed node | 125 s | Not in the guide: another implementation uses it for a similar removal |
| `onNodeIdAssigned` before the node is published | 10 s | Not in the guide: our choice |
| Interview priority of an added node | 2 min | Not in the guide: our choice |

Reading the node list and the route of an added node use the timeouts of the options instead.

## Failure Handling

Every error the library reports derives from `ZWaveException`. Argument errors are thrown before anything is queued.

| Exception | Meaning |
|---|---|
| `ZWaveConnectionException` | The transport could not be opened, failed or was closed, or the controller answered none of the attempts of a frame. The instance cannot be used anymore: dispose it and connect again. Each request the failure ends fails with its own instance around the failure. |
| `ZWaveTimeoutException` | The controller did not acknowledge, answer or report a transmission in time, or a node did not send the report of a Get within `ReportTimeout`. The connection stays up. |
| `ZWaveControllerException` | The controller rejected a request, for example with a NAK or a CAN after the last attempt, or it refused to remove a failed node. |
| `ZWaveTransmitException` | The command reached the controller but not the node; `TransmitStatus` is `NoAck`, `Fail`, `NotIdle` or `NoRoute`. Also thrown without sending for the requests queued to a listening node that was just presumed dead. |
| `ZWaveNetworkOperationException` | An operation did not start, but its start may have reached the controller. `Operation.Completion` says whether the network changed. |
| `InvalidOperationException` | A state does not allow the call, such as network management that is not `Ready`, a node that is not active, or an endpoint that a reinterview set aside. |
| `ArgumentOutOfRangeException` | An option or a value is out of range, or a command needs a later command class version than the endpoint reported. |
| `ObjectDisposedException`, `OperationCanceledException` | The controller was disposed, or the token was canceled. |

```csharp
try
{
    await root.SwitchBinary.SetAsync(true);
}
catch (ZWaveTransmitException exception)
{
    Console.WriteLine($"The node did not receive it: {exception.TransmitStatus}");
}
catch (ZWaveTimeoutException exception)
{
    Console.WriteLine($"No answer in time: {exception.Message}");
}
catch (ZWaveConnectionException)
{
    // The connection is gone: dispose the controller and connect again.
}
```

A program that runs for a long time connects again whenever `Completion` faults:

```csharp
public static async Task RunAsync(IZWaveTransport transport, ZWaveControllerOptions options, CancellationToken stopping)
{
    while (true)
    {
        try
        {
            await using var controller = await ZWaveController.ConnectAsync(transport, options, cancellationToken: stopping);
            controller.StartInterview();
            await controller.Completion.WaitAsync(stopping);
        }
        catch (ZWaveException exception)
        {
            Console.WriteLine($"The connection failed: {exception.Message}");
        }

        await Task.Delay(TimeSpan.FromSeconds(5), stopping);
    }
}
```

Interview failures don't throw: they are logged as Warnings and show in `InterviewOutcome`. Warnings about one node, such as retries and unknown commands, are logged at most once per minute, and the others at Debug.

## Limitations

- **No security:** S0 and S2 are not supported. Nodes are added without encryption, Security and Security 2 commands are not decoded (`UnknownCommandReason.Unsupported`), and the command classes that a securely included node accepts only encrypted cannot be used.
- **No segmented frames:** Transport Service is not supported.
- **No firmware updates:** the Firmware Update Meta Data commands exist only as generated records.
- **No Z-Wave Long Range:** node IDs are 1 to 232.
- **Network management** covers adding, removing and removing failed nodes. There is no SmartStart, no replacing of a failed node, no rebuilding of routes, no joining of another network as a secondary controller, and no backup of the controller's memory. `Nodes` does not change after a removal; connect again.
- **Multi Channel:** only individual endpoints, found one at a time; no End Point Find and no aggregated endpoints.
- **Associations:** only the lifeline of Z-Wave Plus nodes is managed. Other groups need the generated Association commands.
- **Supervision** is answered but not used for outgoing commands, so a command completes on the node's acknowledgement.
- **One request in flight per node,** and a Get holds the node's queue until its report or `ReportTimeout`. The listening nodes are interviewed one at a time.
- **Generic values** (`IZWaveValueReport`) are read only. Byte blocks other than decimals and repeated groups are left out. A byte whose named values zwave.xml writes as bit flags, such as Indicator 0x00 "off", shows only its number. The labels are those of zwave.xml and can read technically.
- **Device database:** product descriptions only, no configuration parameter definitions.
- **Controllers:** the tests replay the recorded startup of an Aeotec Z-Stick Gen5 (500 series). Other controllers are not covered by tests.
- **Link diagnostics:** no rebuilding (healing) or setting of routes, no RSSI of received frames, no Long Range, and fewer values without transmit reports, see [Link diagnostics](#link-diagnostics).
- **Not a NuGet package,** see [Installation](#installation).

## Thread Safety and Events

- The members of `ZWaveController`, `ZWaveNode`, `ZWaveEndpoint` and `ZWaveNetworkOperation` can be used from any thread. The properties of nodes, endpoints and operations read immutable snapshots that the dispatch loop replaces.
- Every state change happens on one dispatch loop per connection, which also raises every event, one at a time and in order. A handler that throws is logged and the next handlers still run.
- A handler must not block, as it delays every other state change and event. Don't wait synchronously for a request in a handler: the request needs the dispatch loop to complete. Start it and continue elsewhere.
- `ZWaveNode.CommandReceived` is raised before `ZWaveController.CommandReceived`, in the order the commands arrived. `InterviewOutcomeChanged` follows the `InterviewStageChanged` or `NodeStatusChanged` of the same change. `NodeAdded` comes before every other event of the added node.
- A supervised command is answered before its events are raised.

| Event | Raised when |
|---|---|
| `ZWaveController.CommandReceived`, `ZWaveNode.CommandReceived` | A node sent a command, decoded and unwrapped |
| `ZWaveController.NodeStatusChanged` | A node's status changed |
| `ZWaveController.InterviewStageChanged` | A node completed an interview stage, or a reinterview lowered it |
| `ZWaveController.InterviewOutcomeChanged` | A node's interview outcome changed |
| `ZWaveController.NodeAdded` | `StartAddNodeAsync` added a node |
| `ZWaveController.LinkStatisticsChanged` | A node's link statistics changed, with `ReadLinkDiagnostics` |
| `ZWaveController.NetworkManagementStateChanged` | `NetworkManagementState` changed |
| `ZWaveNetworkOperation.Changed` | The step, deadline, node ID or found device of an operation changed |

## Architecture and Internals

This section is not needed to use the library.

```mermaid
flowchart TD
    T["Transport: serial port, TCP or your own stream"] --> D["Serial API driver: frames, ACKs, retries, one transaction at a time"]
    D --> L["Dispatch loop: frames and state changes, one at a time"]
    L --> F["Frame handler: decode, Supervision answers, status, events"]
    Q["Node send queues: order, retries, report wait, wake-up"] --> D
    I["Interview scheduler and node interviews"] --> Q
    M["Network management: add, remove, remove failed"] --> D
    G["Interview gate"] -.- I
    M -.- G
    C["Node cache"] -.- I
```

- **Transport** (`Transport`) opens a stream to the controller. On Linux and macOS, the stream of a serial port comes from `Transport/Unix` instead of `System.IO.Ports`, which polls the port every millisecond while it waits for data ([dotnet/runtime#2379](https://github.com/dotnet/runtime/issues/2379)). `SerialPort` still opens and configures the port. The folder can be removed once .NET no longer polls.
- **Serial API** (`SerialApi`) parses and writes frames, acknowledges every received data frame and writes each frame again up to `MaximumSendAttempts` times when it was not acknowledged, with a growing delay. One transaction runs at a time, including the callback it expects. Queued transactions run in their order, except immediate ones, such as Supervision answers, which go first without preempting the transaction in flight. A SendData whose callback is late is aborted with SendDataAbort after `SendDataAbortTimeout`.
- **Network** (`Network`) holds the nodes of one connection, the dispatch loop, one send queue per node, the interview, the node cache writer and the network management. The `ZWaveController`, `ZWaveNode` and `ZWaveEndpoint` types are thin facades over it.
- **Command classes** (`CommandClasses`) holds the generated records and decoder, the encapsulations, the typed APIs and the type registries.
- **Device database** (`DeviceDatabase`) reads the embedded `devices.json.gz` lazily.

The library uses these Serial API functions:

| Function | ID | Use |
|---|---|---|
| GetSerialApiInitData | 0x02 | Node list |
| ApplicationCommandHandler, its bridge variant | 0x04, 0xA8 | Commands from nodes |
| GetControllerCapabilities | 0x05 | Role of the controller |
| GetSerialApiCapabilities | 0x07 | Identity and supported functions |
| SendData, SendDataAbort | 0x13, 0x16 | Commands to nodes |
| GetControllerVersion, GetControllerId | 0x15, 0x20 | Library version, home ID and own node ID |
| GetNodeProtocolInfo | 0x41 | Protocol info of each node |
| ApplicationUpdate, RequestNodeInfo | 0x49, 0x60 | Node information frames |
| AddNodeToNetwork, RemoveNodeFromNetwork | 0x4A, 0x4B | Adding and removing |
| AssignSucReturnRoute, DeleteSucReturnRoute | 0x51, 0x55 | Route of an added node to the controller |
| SerialApiSetup | 0x0B | Transmit reports, with `ReadLinkDiagnostics` and `StopNetworkManagementOnConnect` |
| GetRoutingInfo, GetPriorityRoute | 0x80, 0x92 | Neighbors and route, with `ReadLinkDiagnostics` |
| RemoveFailedNode, IsFailedNode | 0x61, 0x62 | Removing a failed node |

The code in `CommandClasses/Generated` and the embedded device index are produced by `Namotion.ZWave.Generator` and checked in; the generator is not part of the library build. The tests use an in-process simulated controller (`Namotion.ZWave.Tests/Testing/Simulation`), and `Namotion.ZWave.Probe` is a console tool that connects read-only, behind a filter that writes only what reading needs.

## API Overview

The XML documentation of each type is the reference; this lists the main entry points.

| Type | Namespace | Main members |
|---|---|---|
| `ZWaveController` | `Namotion.ZWave` | `ConnectAsync`, `Nodes`, `StartInterview`, `Completion`, `DisposeAsync`, `HomeId`, `OwnNodeId`, `LibraryVersion`, `SerialApiVersion`, `Capabilities`, `NetworkManagementState`, `StartAddNodeAsync`, `StartRemoveNodeAsync`, `StartRemoveFailedNodeAsync`, the events |
| `ZWaveControllerOptions` | `Namotion.ZWave` | See [Configuration](#configuration) |
| `ZWaveNode` | `Namotion.ZWave` | `Id`, `ProtocolInfo`, `Status`, `InterviewStage`, `InterviewOutcome`, `Endpoints`, `DeviceDescription`, `IsControllerInLifeline`, `PingAsync`, `ReinterviewAsync`, `RefreshValuesAsync`, `CommandReceived` |
| `ZWaveEndpoint` | `Namotion.ZWave` | `Index`, `SupportedCommandClasses`, `ControlledCommandClasses`, `CapabilityReports`, `SendAsync`, `GetAsync`, the typed APIs |
| `ZWaveLinkStatistics`, `ZWaveRoute`, `ZWaveRouteSpeed`, `ZWaveRssi`, `ZWaveLinkStatisticsChangedEventArgs` | `Namotion.ZWave.Diagnostics`, `Namotion.ZWave` | `ZWaveNode.LinkStatistics`, `ZWaveNode.ReadLinkDiagnosticsAsync`, `ZWaveController.LinkStatisticsChanged` |
| `ZWaveNetworkOperation`, `ZWaveNetworkOperationResult` | `Namotion.ZWave` | `Step`, `Deadline`, `NodeId`, `RequestStop`, `Completion`, `Changed`; `Outcome`, `IsStopConfirmed` |
| `ZWaveProtocolInfo`, `ZWaveNodeStatus`, `ZWaveInterviewStage`, `ZWaveInterviewOutcome` | `Namotion.ZWave` | What the controller knows about a node, and where it stands |
| `ZWaveException` and its subclasses | `Namotion.ZWave` | See [Failure Handling](#failure-handling) |
| `SerialTransport`, `TcpTransport`, `IZWaveTransport` | `Namotion.ZWave.Transport` | `OpenAsync` |
| `JsonFileNodeCache`, `IZWaveNodeCache`, `ZWaveNetworkSnapshot` | `Namotion.ZWave.NodeCache` | `LoadAsync`, `SaveAsync` |
| `ZWaveCommandClassApi` and the typed APIs | `Namotion.ZWave.CommandClasses` | `IsSupported`, `Version`, the Get and Set methods |
| `IZWaveCommand`, `IZWaveCommand<TSelf>`, `IZWaveValueReport`, `ZWaveReportValue`, the generated records, `UnknownCommand` | `Namotion.ZWave.CommandClasses` | `EncodePayload`, `TryDecode`, the `Encode` extension, `Id`, `Label`, `GetValues` |
| `ZWaveCommandDecoder`, `ZWaveEncapsulation`, `ZWaveReceivedCommand` | `Namotion.ZWave.CommandClasses` | `Decode`, `Encode`, `CreateSupervisionAnswers` |
| `ZWaveCommandClasses`, `ZWaveSensorTypes`, `ZWaveMeterTypes`, `ZWaveNotificationTypes` | `Namotion.ZWave.CommandClasses` | `GetLatestVersion`, `All`, `Get` |
| `ZWaveDeviceDatabase`, `ZWaveDeviceDescription` | `Namotion.ZWave.DeviceDatabase` | `TryFind`, `GetManufacturerName` |

## Definitions and Licenses

The generated command classes come from `zwave.xml` of the Z-Wave Alliance (BSD-3-Clause). The sensor, scale, meter and notification tables and the embedded device index come from zwave-js (MIT). [Definitions/README.md](Definitions/README.md) lists their sources and versions, explains how to update them, and has the license texts.

The library itself is licensed under the [MIT license](../../../LICENSE) of this repository.
