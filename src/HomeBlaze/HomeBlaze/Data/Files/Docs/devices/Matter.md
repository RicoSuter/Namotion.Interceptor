---
title: Matter
icon: Hub
---

# Matter

The Matter integration controls Matter devices on Wi-Fi, Ethernet and Thread. It talks to [matterjs-server](https://github.com/matter-js/matterjs-server), the Matter controller of the Open Home Foundation that Home Assistant uses, which runs as a separate container and owns the Matter fabric, commissioning, secure sessions and subscriptions. HomeBlaze mirrors every commissioned device, maps lights, plugs and sensors to the HomeBlaze interfaces, and keeps every Matter attribute readable by path.

## Setup

### Platforms

| Platform | Matter server | Status |
|---|---|---|
| Linux | compose profile `matter` | Supported and tested |
| macOS | matterjs-server run with Node | Supported by matterjs-server, not tested with HomeBlaze |
| Windows | on a Linux machine or a Mac | HomeBlaze only; matterjs-server does not support Windows |

matterjs-server supports only recent 64-bit Linux and macOS 14 or newer, see its [OS requirements](https://github.com/matter-js/matterjs-server/blob/main/docs/os_requirements.md); Bluetooth commissioning works on both. On macOS, run matterjs-server 1.5.0 or newer with Node as its [README](https://github.com/matter-js/matterjs-server#readme) describes, and set the controller's `ServerUrl` to `ws://localhost:5580/ws`. On Windows, run the server on a Linux machine or a Mac and set `ServerUrl` to `ws://<host>:5580/ws`, on a trusted network only (see [Security](#security)), or add the devices in another ecosystem and share them to HomeBlaze with a pairing code. A `unix://` URL, the default included, is a configuration error on Windows, which the controller's status explains. Docker Desktop on macOS and Windows cannot use the compose profiles: it runs containers in a virtual machine, so host networking does not reach the LAN, which Matter needs (see [Matter server](#matter-server)).

### Matter server

The `matter` profile of the [compose file](../administration/installation.md) runs matterjs-server. Start it with:

```bash
docker compose --profile matter up -d
```

If you use the [updater](../administration/installation.md#updater), add `matter` to `COMPOSE_PROFILES` in `.env` instead, such as `COMPOSE_PROFILES=updater,matter`, and run `docker compose up -d`, so the profile stays on after updates.

The server uses host networking, which Matter needs for IPv6 link-local addresses and mDNS, and listens only on the Unix socket `data/Matter/Server/matter.sock`, which HomeBlaze sees as `/data/Matter/Server/matter.sock`; no port is opened on the network.

`data/Matter/Server` holds the fabric's keys, which control every commissioned device. Back it up with the rest of the [data folder](../administration/installation.md#data-folder) and keep every copy as safe as the installation itself. Without the keys, every device has to be reset and added again.

### Bluetooth

New Wi-Fi and Thread devices are commissioned over Bluetooth, which needs a Bluetooth adapter on the server's host with BlueZ, the Linux Bluetooth service, running; on a host without BlueZ, such as Ubuntu Server, install it with `sudo apt install bluez`. To turn Bluetooth on:

1. In the compose file, uncomment the three lines of the Bluetooth block at the end of the `matter-server` service: remove `# `, the hash and the space, at the start of each line, so that the indentation YAML needs stays.
2. Run `docker compose --profile matter up -d`.
3. Check that the controller shows **Bluetooth: on**.

The server uses the host's first BlueZ adapter. The block mounts the host's D-Bus, through which the server reaches BlueZ, and turns AppArmor off for this container: on hosts with AppArmor, such as Ubuntu, Docker's default profile blocks every D-Bus message from a container. The other protections stay: a read-only file system, a non-root user and seccomp. D-Bus treats the container as host user 1000, which is why Bluetooth is off by default. Rootless Docker and Podman run the container as another host user, so D-Bus needs a uid mapping that keeps user 1000.

### Controller

Create a **Matter controller** (group Integrations). There is one per installation.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ServerUrl` | string | `unix:///data/Matter/Server/matter.sock` | The server's socket by its absolute path (`unix:///path`), not on Windows, or its WebSocket URL (`ws://host:5580/ws`, or `wss://` for a server behind TLS) |
| `RetryInterval` | TimeSpan | 30 s | Wait before connecting again after a failed or lost connection; zero or less uses the default, and at most about 24.8 days is waited |

```json
{
  "$type": "Namotion.Devices.Matter.MatterController",
  "serverUrl": "unix:///data/Matter/Server/matter.sock",
  "retryInterval": "00:00:30"
}
```

The controller shows its connection (`IsConnected`, `Status`, `StatusMessage`), the server version and whether the server has Bluetooth, Wi-Fi credentials and a Thread dataset. It has its own page, **Matter** in the navigation under the folder that holds it: the nodes with their devices and raw values, the **Add device** panel and the **Wi-Fi and Thread** section. Its widget on a page shows the connection or why there is none, the number of nodes, the server version, what the server can commission with and, while connected with a `ws://` server URL, a link to the server's own dashboard (plain HTTP on the same host and port). On a port other than 5580, the dashboard asks for the WebSocket URL once; the link fills it in, so you only confirm it, and the dashboard remembers it. The dashboard is not linked for the Unix socket, which the browser cannot reach. Saving the controller with a changed `ServerUrl` closes the connection and connects to the new URL; saving it with only a changed `RetryInterval`, or unchanged, keeps a running connection. Either way a wait before the next attempt ends, so saving after a lost connection connects again at once.

## Adding Devices

On the Matter page, enter the device's QR code payload (`MT:...`, the text of the QR code) or its 11- or 21-digit manual pairing code in **Add device** and select **Add device**. The panel first shows what the code says: the vendor and product IDs and how the device can be found, which a manual code does not say. Commissioning can take a few minutes, during which the panel shows a progress bar; the server gives up by itself when it finds no device, by default after 3 minutes. **Cancel** only stops waiting: the server has no way to stop commissioning, so the device can still appear. You can start another attempt at once; if it fails while the canceled one still runs, the panel says "The previous commissioning is still running.", because the device and the server stay busy with the first one until it succeeds or the server gives up. A definitive answer, such as an invalid code or a rejected pairing code, keeps its own message. HomeBlaze tracks the canceled attempt only while the connection to the server lasts: the server keeps commissioning after a reconnect, but HomeBlaze no longer knows of it. The new node appears in the list marked **New** and opens.

The controller's **Commission device** operation does the same from the subject browser, and agents can run it with a code you give them.

- A device that is already on your network, such as a device shared from Apple Home, Google Home or Alexa, or a bridge, is found on the network. In the other ecosystem, choose the option that turns on pairing mode or shares the device with another controller, and use the code it shows.
- A new Wi-Fi or Thread device is commissioned over Bluetooth, which needs [Bluetooth](#bluetooth) on the server and the Wi-Fi credentials or the Thread dataset that the server hands to the device. When a QR code names only Bluetooth and the server has no Bluetooth adapter, the panel says so and does not start. When the server has an adapter but neither Wi-Fi credentials nor a Thread dataset, the panel says so, offers to set them and does not start; with either one set, commissioning starts.
- A QR code that names neither Bluetooth nor the network, such as one that names only the device's own Wi-Fi access point, which the server does not use, is searched on the network only.
- A manual code does not say how the device can be found, so the server tries Bluetooth when it has an adapter.

The panel and the operation report a failure in plain words, such as "The pairing code is not valid.", "No device found. Is it in pairing mode and on the same network?" or "The device rejected the pairing code."; the log holds the server's technical error.

### Wi-Fi and Thread credentials

A Wi-Fi or Thread device added over Bluetooth gets the network to join from the Matter server: a Wi-Fi device the Wi-Fi network name (SSID) and password, a Thread device the Thread network's active operational dataset. Set them in the **Wi-Fi and Thread** section of the Matter page before you add such a device. The dataset is the hex text a Thread border router exports, for example `ot-ctl dataset active -x` on an OpenThread Border Router; spaces and line breaks are removed. The password and the dataset are hidden as you type them. The values go to the server, which stores them; HomeBlaze stores neither, and the page header shows only whether each is set.

### Philips Hue Bridge

1. In the Hue app, open Settings, then Matter (the bridge must have firmware with Matter support), and add a smart home controller. The app shows a setup code.
2. Enter that code in **Add device** on the Matter page.
3. The bridge appears as a node; each Hue light becomes the light class of its Matter device type, such as a `MatterExtendedColorLight` with on/off, brightness, color temperature and color for a color bulb, and Hue sensors become sensor devices. Names come from the Hue app.

## Removing a device

Select the node on the Matter page and select **Remove**, or use the node's Delete button in the subject browser. Both run **Remove**, which decommissions the device and removes it from the server, and the node leaves the list once the server reports it removed. It asks for confirmation, and agents cannot run it.

## Adding a device again

A device that was reset, or that belonged to another installation, is added like a new one: reset it to factory settings as its manufacturer describes, often by holding a button for several seconds, then add it with its pairing code. A device shared from another ecosystem needs no reset, only a new pairing code from that ecosystem. Remove the old node first if it is still listed. The device gets a new node ID, so its path changes (`/Devices/Matter/Nodes[<new ID>]/...`): update pages and automations that use the old path.

## Moving to another host

To move the Matter integration to another host together with its devices, move `data/Matter/Server` with the rest of the data folder. It holds the [fabric's keys](#matter-server) and the commissioned nodes, so the devices stay commissioned and HomeBlaze finds them again under the same paths.

1. Stop HomeBlaze and the Matter server on the old host: `docker compose --profile matter stop`.
2. Copy the whole compose folder, with the compose file, `.env` and `data`, to the new host as root, for example with `sudo rsync -a` or on a USB disk.
3. On the new host, which must be on the same network as the devices (see [Matter server](#matter-server)), update `COMPOSE_DIR` in `.env` if the folder's path changed, then start with `docker compose --profile matter up -d`, or with `docker compose up -d` when `COMPOSE_PROFILES` lists `matter`.

Never run the old and the new host at the same time with the same `data/Matter/Server`: both would open sessions to the devices as the same controller, so each disturbs the subscriptions and commands of the other. Once the new host runs, delete the old copy. With only a few devices, setting up the new host from scratch and [adding the devices again](#adding-a-device-again) is simpler, and the new fabric leaves nothing of the old one behind.

## Removing the Matter integration

1. While the server is connected, remove each device with **Remove** on the Matter page or its node's Delete button. A device that cannot be reached stays on the fabric; reset it to factory settings before adding it elsewhere.
2. Delete the Matter controller.
3. Run `docker compose --profile matter rm -sf matter-server matter-server-init`, and remove `matter` from `COMPOSE_PROFILES` in `.env` if it is listed there.
4. When you no longer need it, delete the server's data with `sudo rm -rf data/Matter`. **This cannot be undone**: without the [fabric's keys](#matter-server), every device has to be reset and added again.

## Troubleshooting

- **"The socket ... does not exist. Start the Matter server (compose profile "matter")."**: the server is not running. Start the profile with `docker compose --profile matter up -d` and check `docker compose --profile matter logs matter-server`. When that log is empty, the init service failed and kept the server from starting: check `docker compose --profile matter logs matter-server-init`.
- **Bluetooth does not work**, the controller shows **Bluetooth: off**, or the server log shows `write EPIPE`: check that the whole [Bluetooth](#bluetooth) block is uncommented, including `security_opt`, that the host has an adapter (`bluetoothctl list`) that is powered on and not blocked (`bluetoothctl power on`, `sudo rfkill unblock bluetooth`), and that BlueZ runs (`systemctl status bluetooth`).
- **"The Matter server has schema version ..."**: the server is older than matterjs-server 1.5.0 (schema version 14); update the image.
- **"No device found. Is it in pairing mode and on the same network?"**, or **"No device found. Is it in pairing mode, and on the same network or close to the Matter server's Bluetooth adapter?"** after a search that also used Bluetooth: a device closes its pairing mode after some minutes, and many open it again when powered off and on, such as by taking the battery out and putting it back. Otherwise IPv6 or mDNS does not reach the device, so check that the server runs with [host networking](#matter-server) on the same network, or move the device closer to the Bluetooth adapter.
- **A bridged device shows no values**: the bridge reports it unreachable; check the device in the bridge's own app.

## Subjects

```
Matter controller                         /Devices/Matter
 └─ Nodes[nodeId]                         MatterNode: one commissioned device or bridge
     ├─ Clusters[clusterId]               raw clusters of endpoint 0 (Basic Information, ...)
     └─ Devices[endpoint]                 MatterDevice or a device class
         ├─ Clusters[clusterId]           raw clusters of the endpoint
         └─ Parts[endpoint]               child endpoints, such as the sensors of a multi-sensor
```

A node shows the manufacturer, model, product code, serial number and hardware revision (`HardwareRevision`) of the device and whether it is connected. A bridge such as the Hue Bridge is one node whose devices are the bridged devices. Keys are Matter IDs, so paths stay stable: `/Devices/Matter/Nodes[1]/Devices[3]` is endpoint 3 of node 1.

| Class | Matter device types | Interfaces |
|---|---|---|
| `MatterOnOffLight` | On/Off Light | `ILightbulb` |
| `MatterDimmableLight` | Dimmable Light | as `MatterOnOffLight`, and `IBrightnessState`/`Controller` |
| `MatterColorTemperatureLight` | Color Temperature Light | as `MatterDimmableLight`, and `IColorTemperatureState`/`Controller` |
| `MatterExtendedColorLight` | Extended Color Light | as `MatterColorTemperatureLight`, and `IColorState`/`Controller` |
| `MatterPlug` | On/Off Plug-in Unit | `ISwitchDevice` |
| `MatterTemperatureSensor` | Temperature Sensor | `ITemperatureSensor` |
| `MatterHumiditySensor` | Humidity Sensor | `IHumiditySensor` |
| `MatterOccupancySensor` | Occupancy Sensor | `IPresenceSensor` |
| `MatterContactSensor` | Contact Sensor | `IDoorSensor` (in contact is closed) |
| `MatterLightSensor` | Light Sensor | `ILightSensor` |
| `MatterButton` | Generic Switch with momentary buttons | `IButtonDevice`, events of type `ButtonEvent` |
| `MatterDevice` | every other device type | `IDeviceInfo`, `IConnectionState` and the raw clusters |

Every device shows its identity (`IDeviceInfo`): a bridged device and each of its parts show the identity the bridge reports for that bridged device, every other device shows the node's. A device has an **Identify** operation when it can identify itself, for example by blinking. A light offers what its device type can do; when it lacks a cluster or feature its type allows, such as color temperature on an extended color light, it shows no value for it, and the matching operation reports that it is not supported. While a device is not connected, its operations report "The device is not connected." instead. Brightness, color temperature and humidity are fractions from 0 to 1 (shown as percent), temperatures are in °C and illuminance in lux. A device title is the name the bridge reports for the device. Without one, a bridged device takes the product name the bridge reports for it, a part of a bridged device the name of that bridged device, and every other device the name set on the node, else the node's product name. A bridged device without any name of its own takes the bridge's name with its endpoint number ("Living Room Bridge 3"), never the bare bridge name. When devices of one node, or parts of one device, would get the same title from such a fallback, each gets its endpoint number, such as the outlets of a power strip ("Power Strip 1", "Power Strip 2").

### Conversions

| Value | Matter attribute | Conversion |
|---|---|---|
| Temperature (°C) | Temperature Measurement MeasuredValue (0.01 °C) | value / 100 |
| Humidity (0 to 1) | Relative Humidity Measurement MeasuredValue (0.01 %) | value / 10000 |
| Illuminance (lux) | Illuminance Measurement MeasuredValue (10,000 × log10(lux) + 1) | 10^((value - 1) / 10000), rounded to 0.01 lux; 0, too low to measure, gives 0 |
| Presence | Occupancy Sensing Occupancy | the Occupied bit |
| Door state | Boolean State StateValue | `true` (in contact) is `Closed`, `false` is `Open` |
| On | On/Off OnOff | as is; turning on and off sends On and Off |
| Brightness (0 to 1) | Level Control CurrentLevel (1 to 254) | value / 254, also while the light is off, when it is the level the light turns on at (see [Brightness while a light is off](#brightness-while-a-light-is-off)); setting 0 sends Off, any other value MoveToLevelWithOnOff with the level clamped to MinLevel and MaxLevel (a MinLevel or MaxLevel of 0 counts as 1, and a MinLevel above MaxLevel gives MaxLevel) |
| Color temperature (0 warm to 1 cool) | Color Control ColorTemperatureMireds | (max - value) / (max - min) over ColorTempPhysicalMinMireds and ColorTempPhysicalMaxMireds, clamped; empty unless the light is in color temperature mode. Setting it sends MoveToColorTemperature with ExecuteIfOff in OptionsMask and OptionsOverride, so it also applies while the light is off |
| Color (`#RRGGBB`) | Color Control, by color mode | Hue and saturation mode: CurrentHue × 360 / 254 (EnhancedCurrentHue × 360 / 65536 in enhanced mode) and CurrentSaturation / 254, as HSV with full value. XY mode: CurrentX and CurrentY / 65536 as CIE xy with Y = 1, through sRGB (D65) scaled to the largest channel. Empty in color temperature mode. Setting it sends MoveToColor when the light has the XY feature, else MoveToHueAndSaturation when it has the hue and saturation feature, both with ExecuteIfOff in OptionsMask and OptionsOverride, so it also applies while the light is off. Brightness stays with Level Control |

A `MatterButton` turns the events of the Switch cluster into its `ButtonState`:

| Switch event | `ButtonState` |
|---|---|
| InitialPress | `Down` |
| LongPress | `Repeat` |
| ShortRelease | `Release` |
| LongRelease | `LongRelease` |
| MultiPressComplete | `Release`, only on a switch without the MomentarySwitchRelease feature, which sends no ShortRelease |
| MultiPressOngoing | none |

Once a `Release` or `LongRelease` is published, `ButtonState` returns to `None`, as with the other button devices: the button is no longer pressed. While the device is not connected, `ButtonState` is empty, but its presses are still published; once the device is connected again, it is `None`.

### Availability

A node is connected while the server reaches it, and a bridged device while its bridge reports it reachable. While a node or device is not connected, its readings are empty, so automations treat them as unknown; its name and identity stay. The values return as soon as the device reports again. When a bridged device is reachable again, HomeBlaze reads its node again, as the server does not send its unchanged values; a read that fails with an error that can pass, a server error or a timeout, is retried, waiting from 1 second up to 1 minute, until it succeeds, the node is gone or the connection ends. A report of the device while a read runs adds one more read after it. When HomeBlaze loses the connection to the server, every reading is empty until it has connected again, which it tries every `RetryInterval`. When HomeBlaze shuts down, the readings keep their last values and only the controller, nodes and devices report disconnected, as with the other integrations, so the history gets no empty value at each shutdown. A command or operation that waits while the connection ends fails with "The connection to the Matter server was closed." after a change of `ServerUrl` or shutdown, or "The connection to the Matter server was lost." otherwise.

### Raw Matter attributes

Every attribute of every supported cluster is a property of the cluster subject under `Clusters`, in the units of the Matter specification, with times as date and time and durations as time spans (such as the hold time of an occupancy sensor), for example `/Devices/Matter/Nodes[1]/Devices[3]/Clusters[6]/OnOff` (cluster 6 is On/Off). These properties are readable by path in pages and automations, but they are not recorded in the history, not listed in the property panel and not offered to agents: the device classes above own the recorded values. The Matter page lists them: select a node, then a cluster of the node or of one of its devices, and its values show as they change. Numbers show in the units of the specification. A time shows as date and time in your time zone, as elsewhere in HomeBlaze, and a local time of the device, such as the local time of the Time Synchronization cluster, as the device has it, without a time zone. A duration shows with its units, such as `5m` or `1h30m`, as the operation dialog accepts it, an enum its name with its number, such as `Toggle (2)`, and the lists of attribute, command, event and cluster IDs and the vendor and product IDs show in hex, such as `[0x0000, 0x4001]` or `0xFFF1`. Lists show their items and structs their fields with the names the server uses, such as `[{deviceType: 256, revision: 1}]`. A struct field shows as the server sends it: a time as a number since 2000-01-01, in seconds or, for a microsecond field, in microseconds, a duration in seconds, and a field the device leaves out not at all. Clusters that a manufacturer defines itself are not shown.

The commands of a cluster are operations of the cluster subject, so even a device without a HomeBlaze class can be controlled: open the cluster in the subject browser and run, for example, `Toggle` on cluster 6. Numbers are entered as plain numbers in the cluster's units, times as date and time and durations with a unit, such as `60s`, `5m` or `1h30m`, or as `00:05:00`; a duration without a unit is refused. An optional field left empty is not sent, so the device uses its default, such as the default open duration of a valve. Commands that answer with a response, such as Start of an operational state, a mode change or launching an app or URL, are not offered as operations at all; code can call their methods. Commands that administer the device, the fabric, access, keys, certificates, PINs or the network (commissioning, network, firmware updates, door lock users and codes, parental control PINs, camera streams) are not offered as operations. Commands that unlock, open, disable a safety or parental protection or start something hazardous ask for confirmation and cannot be run by agents: unlocking a door lock, moving a closure (a door, gate, garage door or window), opening a valve, suppressing, disabling or resetting an alarm, saving or removing a camera preset, loosening parental controls, starting a microwave oven, charging an electric vehicle or running an action a bridge defines.

### Events

A `MatterButton` publishes a `ButtonEvent` for each press (`Down`), long press (`Repeat`), release (`Release`) and long release (`LongRelease`), which automations can trigger on. Every other Matter event is published by its cluster subject as its own event type, such as `SwitchMultiPressCompleteEvent` with the number of presses, or `BooleanStateStateChangeEvent`. An event carries the time the device reports when that is a date and time; when the device reports the time since it started, or no time, the event carries the time it was received. An event whose number is not newer than the last event of its node, such as one the server delivers again after it restarted, is dropped. The numbering starts anew when a node is commissioned again under the same node ID, or when the device behind a node ID changes (its UniqueID, else its vendor ID, product ID and serial number), such as after the server's storage was reset while HomeBlaze was not connected. An observer that throws is logged with its type and stays subscribed; the connection, the other observers and later events are not affected, so every observer gets every event. When a device or cluster is removed or replaced, or its node is removed, its events complete; they do not complete when HomeBlaze shuts down.

## Limitations

- Device classes exist only for the device types listed under [Subjects](#subjects). Door locks, window coverings, energy measurement and thermostats are controlled through their raw clusters.
- Clusters that a manufacturer defines (issue #1061), group commands, firmware updates, Intermittently Connected Devices management and camera streaming (stream management, push transport and WebRTC) are not supported, and there is no QR code scanning with the camera. Camera settings (pan, tilt, zoom and presets) and zone management are offered as operations; saving or removing a preset and removing a zone or trigger require confirmation.

## Security

matterjs-server has no authentication: whoever reaches its socket or port controls every device of the fabric. The compose profile therefore opens no port. If you run the server with a `ws://` URL, keep that port on a trusted network. Wi-Fi passwords and Thread datasets are stored by the server, never by HomeBlaze. The mode 700 of `data/Matter/Server` keeps other local users out, but a host user with uid 1000 can read the fabric's keys and use the socket.

## Design Decisions

### Generated subjects instead of a connector

Matter's data model is standardized, so subjects generated from it cover every cluster, and the device classes map them to the HomeBlaze interfaces. A connector that maps attributes to properties of any subject, like the Modbus connector, pays off when users model their own subjects; here its only user would be the generated code.

### Device classes own the values, raw clusters stay readable

The device classes expose the HomeBlaze interfaces as `[Derived]` `[State]` properties in HomeBlaze units, computed from the generated cluster subjects, which hold every Matter attribute as a tracked property without `[State]`.

- Alternatives: (A) raw properties with `[State]` as well, which records every value twice, under the raw path and the device path, and offers both to agents; (B) only raw cluster subjects, with the HomeBlaze interfaces on the cluster subjects, which spreads one device over several subjects and leaves values in specification units; (C) the chosen design.
- A `[State]` option that shows raw values in a collapsed Diagnostics group of the property panel without recording them was planned and is deferred to issue #1060. Until then raw values are read by path.
- Derived rather than set: the interceptor recalculates a derived property when any property its getter read changes, also on another subject and also when the `Clusters` dictionary is replaced. Applying a raw value is therefore the only write, and clearing raw values while a device is unavailable empties the device values without further code. A device that set its own properties from each cluster update would need a second write path that must be kept in step.

### One light class per Matter light device type

Each Matter light device type (On/Off, Dimmable, Color Temperature and Extended Color Light) has its own class, each adding to the one before it.

- Why: a light offers only the values and operations its type can have, so an on/off light shows no brightness and no brightness operation; one class with every light interface would show empty values and operations that always fail on most lights.

### Endpoint tree

A node's endpoints become devices and parts by the server's endpoint parents: endpoint 0 is the node, an Aggregator that is not also a Bridged Node only groups and is skipped, a Bridged Node is a device named by its Bridged Device Basic Information, and the children of a device are its parts, which take the identity of the bridged device they belong to. matterjs-server sends the endpoint parents in every node since schema version 14, the oldest HomeBlaze supports, and derives them from the Descriptor PartsLists of all endpoints together. An endpoint whose parent the server does not know yet has no parent entry and is a top-level device until a node update places it. Parents that form a cycle, also an endpoint that is its own parent, are malformed: the node is logged and left out, also when a node update brings them, until an update can be read, and the other nodes still show. The device class follows the endpoint's device types with a fixed priority, and a device whose types or parent change is replaced.

- Alternatives: a flat list of endpoints, which splits a bridged multi-sensor into unrelated sensors and shows aggregators as devices; the PartsList alone, which lists every descendant, not only children; deriving the parents from the PartsLists in HomeBlaze as a fallback, which only a server older than schema version 14 would need.

### Brightness while a light is off

A dimmable light's `Brightness` is its CurrentLevel also while it is off, which is the level it turns on at, and `IsOn` says whether it is on, as `IBrightnessState` describes it. Philips Hue lights report brightness the same way.

- Why: Matter keeps CurrentLevel while a light is off with On/Off, so reporting 0 would need a second rule that hides a value the light holds, and turning the light on would show its brightness jump from 0.
- Alternatives: 0 while off, which loses the level the light turns on at.

Setting the color temperature or color of a light that is off applies it too (ExecuteIfOff), so the light shows it at the next turn-on, as brightness is the level it turns on at. Without ExecuteIfOff, a light ignores a color command while it is off unless its Options attribute says otherwise.

### Generated operations with deny and confirm lists

Commands become operations of their cluster subject, so devices without a HomeBlaze class stay controllable from the user interface and by agents. A command is an operation when it answers with a status and its fields can be entered in the operation dialog; small integers are entered as plain numbers and checked against their range, times as date and time and durations with a unit; a value that its Matter type cannot hold, such as a fraction of a second, is refused naming the field. Commands that answer with a response are not operations, because the dialog cannot show the response. A deny list removes the commands that administer the device, the fabric, access, keys, certificates, PINs or the network. A command requires a person's confirmation, which also keeps agents from it, when it unlocks, opens, disables a safety or parental protection, or starts something hazardous: every command the specification marks as timed, such as unlocking or moving a closure (a door, gate, garage door or window), unless it only makes the device safer, such as locking, and a confirm list of the others, such as opening a valve, suppressing an alarm or running an action a bridge defines, which is opaque and can open things. Window coverings stay unconfirmed, like the roller shutters of other integrations. A snapshot test lists every generated operation with its confirmation, so a new data model shows each new operation in review.

- Alternatives: no generated operations, which leaves unmapped devices unusable without code; operations for every command, which would let agents decommission devices or change door lock codes; an allow list, which would have to grow with every new device type; a confirm list without the timed rule, which would miss a new timed command, although the specification requires timed invokes exactly for commands where an unintended invoke is dangerous.

### Keys are Matter IDs, manufacturer clusters skipped

Nodes, devices and clusters are keyed by their Matter IDs in the protocol's types: node IDs as `ulong`, because operational node IDs use the full 64-bit range, endpoint numbers as `ushort` and clusters by their full 32-bit ID. Clusters that a manufacturer defines have no generated subject and are not shown in this version (issue #1061); their IDs, which carry the vendor ID in the upper bits, fit the key type, so they can be added later without changing paths.

### One storage folder per subject

Each container of the Matter controller keeps its data in its own folder under `data/Matter`; the server's is `data/Matter/Server`.

- Why: one folder per subject, with room for more containers such as a Thread border router; each container mounts only its own folder, so it cannot reach a sibling's files.
- Alternatives: (A) `data/Matter` for the server, with sibling containers in folders like `data/Thread` beside it, which spreads one subject over several top-level folders; (B) nested folders, which would put the other containers' files inside the server's mount.

### No discovery and no setup component

There is one controller per installation, created with the default socket, and a Matter device cannot be added without its pairing code anyway. Discovering commissionable devices would show devices that still need their code, so the integration offers commissioning with a code instead.

### A Matter page beside the generic subject browser

The controller has a page with the nodes, their raw values, the Add device panel and the credentials, while nodes and devices keep the generic interface-driven display and their operations in the subject browser, which the page links to.

- Alternatives: only a widget and the generic browser, which has no place to show the raw values that are not in the property panel (issue #1060) and no guided commissioning; a page per node, which spreads the raw values over many pages and needs a page component for generated classes.

### Raw values per selected cluster

A node detail lists the clusters of the node and of each device as chips, and the selected cluster of each shows a table of its values below them. The values are read from the generated property metadata of the cluster subject, not by reflection, and the page renders again when a shown value changes.

- Alternatives: every cluster expanded, which shows hundreds of values for a bridge and makes the page watch all of them; one dialog per cluster, which hides the node list and shows one cluster at a time; expansion panels, which the prototype showed take a full row per cluster where chips wrap into a few lines.

### One button that checks the code and adds the device

**Add device** decodes the code, shows what it reveals, checks the prerequisites and starts commissioning in one step, and stops with the reason when a prerequisite is missing.

- Alternatives: decoding while the code is typed, which sends a request per change and has to drop answers that arrive after a newer code; a separate Check button, which costs a click on the common path, where the information matters mostly when something is missing.

### Commissioning stays an operation, credentials stay on the page

The controller keeps its **Commission device** operation, so the subject browser and agents can add a device with a code a person hands them. Wi-Fi credentials and the Thread dataset are set only on the page, never through an operation, so a password never passes the generic operation dialog or an agent.

- Alternatives: commissioning only on the page, which removes the agent path a person can still choose; credentials as operations, which would offer them to agents and pass the password through the generic operation dialog.

### Cancel stops waiting

Leaving the page stops the wait as Cancel does. The commissioned node is found by the node ID that commissioning returns, so it is marked and opened when its `node_added` event arrives, before or after the answer. The controller keeps tracking a canceled request until the server answers it or the connection ends, also after leaving the page, so a new attempt starts at once and one that fails meanwhile names the running commissioning as the likely cause; a definitive answer of the code or the device keeps its own message. Only canceled requests count: an attempt that another caller, such as a second browser tab or an agent, still waits for reports its own failures to that caller.

- Alternatives: no Cancel, which leaves the panel waiting for up to 3 minutes; hiding the node that appears after a cancel, which would hide a device the fabric now holds; blocking new attempts until the canceled one ends, which holds back a new code for a different device for up to 3 minutes.

## Development

The Aspire AppHost starts matterjs-server when `AppHost:Matter` is `true` (for example `dotnet run --project src/HomeBlaze/HomeBlaze.AppHost -- --AppHost:Matter=true`). It uses host networking, which Docker supports on Linux only, and listens on `127.0.0.1:5580`; set the controller's `ServerUrl` to `ws://localhost:5580/ws`.

The integration is built on three libraries, each documented in its README: [Namotion.Matter](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Matter/README.md), the client of matterjs-server with the generated cluster types, [Namotion.Matter.Generator](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Matter.Generator/README.md), which generates those types from the matter.js model, and [Namotion.Devices.Matter.Generator](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Devices.Matter.Generator/README.md), which generates the cluster subjects and decides which commands become operations.
