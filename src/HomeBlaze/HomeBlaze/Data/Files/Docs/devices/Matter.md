---
title: Matter
icon: Hub
---

# Matter

The Matter integration controls Matter devices on Wi-Fi, Ethernet and Thread. It talks to [matterjs-server](https://github.com/matter-js/matterjs-server), the Matter controller of the Open Home Foundation that Home Assistant uses, which runs as a separate container and owns the Matter fabric, commissioning, secure sessions and subscriptions. HomeBlaze mirrors every commissioned device, maps lights, plugs and sensors to the HomeBlaze interfaces, and keeps every Matter attribute readable by path.

## Setup

### Matter server

The `matter` profile of the [compose file](../administration/installation.md) runs matterjs-server with host networking, which Matter needs for IPv6 link-local addresses and mDNS. `data/Matter` holds one folder per service of the Matter controller, and `data/Matter/Server` is the server's: its fabric, nodes and credentials. The server runs as user 1000, so create its folder with that owner first, otherwise compose creates it owned by root and the server can neither store data nor listen:

```bash
sudo install -d -m 700 -o 1000 -g 1000 data/Matter/Server
docker compose --profile matter up -d
```

The command creates the folder with mode 700, or sets that owner and mode on an existing folder. It does not change the owner of files that are already in the folder. Missing parent folders (`data`, `data/Matter`) are created owned by root, so the server can write only its own folder.

The server listens only on the Unix socket `data/Matter/Server/matter.sock`, which HomeBlaze sees as `/data/Matter/Server/matter.sock` through its own `data` mount, so no port is opened on the network. Back up `data/Matter/Server` with the rest of the data folder: it holds the fabric's keys, and without them every device has to be commissioned again.

### Controller

Create a **Matter controller** (group Integrations). There is one per installation.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ServerUrl` | string | `unix:///data/Matter/Server/matter.sock` | The server's socket (`unix:///path`) or WebSocket URL (`ws://host:5580/ws`) |
| `RetryInterval` | TimeSpan | 30 s | Wait before connecting again after a failed or lost connection; zero or less uses the default |

```json
{
  "$type": "Namotion.Devices.Matter.MatterController",
  "serverUrl": "unix:///data/Matter/Server/matter.sock",
  "retryInterval": "00:00:30"
}
```

The controller shows its connection (`IsConnected`, `Status`, `StatusMessage`), the server version and whether the server has Bluetooth, Wi-Fi credentials and a Thread dataset.

### Development

The Aspire AppHost starts matterjs-server when `AppHost:Matter` is `true` (for example `dotnet run --project src/HomeBlaze/HomeBlaze.AppHost -- --AppHost:Matter=true`). It uses host networking, which Docker supports on Linux only, and listens on `127.0.0.1:5580`; set the controller's `ServerUrl` to `ws://localhost:5580/ws`.

## Adding Devices

Run the controller's **Commission device** operation with the device's QR code payload (`MT:...`, the text of the QR code) or its 11- or 21-digit manual pairing code. The device then appears under `Nodes`. Commissioning can take a few minutes; the server gives up by itself when it finds no device, by default after 3 minutes.

- A device that is already on your network, such as a device shared from Apple Home, Google Home or Alexa, or a bridge, is found on the network. In the other ecosystem, choose the option that turns on pairing mode or shares the device with another controller, and use the code it shows.
- A new Wi-Fi or Thread device is commissioned over Bluetooth, which needs a Bluetooth adapter on the server (uncomment the Bluetooth lines of the compose service: the D-Bus mount, `BLUETOOTH_ADAPTER` and `NOBLE_BINDINGS: dbus`, which makes the server use the adapter through BlueZ) and the Wi-Fi credentials or the Thread dataset that the server hands to the device. When a QR code names only Bluetooth and one of them is missing, the operation says so and does not start.
- A manual code does not say how the device can be found, so the server tries Bluetooth when it has an adapter.
- HomeBlaze cannot set Wi-Fi credentials or a Thread dataset yet, so in this version commission devices that are already on the network.

The operation reports a failure in plain words, such as "The pairing code is not valid.", "No device found. Is it in pairing mode and on the same network?" or "The device rejected the pairing code."; the log holds the server's technical error.

### Philips Hue Bridge

1. In the Hue app, open Settings, then Matter (the bridge must have firmware with Matter support), and add a smart home controller. The app shows a setup code.
2. Run **Commission device** with that code.
3. The bridge appears as a node; each Hue light becomes the light class of its Matter device type, such as a `MatterExtendedColorLight` with on/off, brightness, color temperature and color for a color bulb, and Hue sensors become sensor devices. Names come from the Hue app.

### Removing a device

The node's Delete button runs **Remove**, which decommissions the device and removes it from the server. It asks for confirmation, and agents cannot run it.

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

Every device shows its identity (`IDeviceInfo`): a bridged device and each of its parts show the identity the bridge reports for that bridged device, every other device shows the node's. A device has an **Identify** operation when it can identify itself, for example by blinking. A light offers what its device type can do; when it lacks a cluster or feature its type allows, such as color temperature on an extended color light, it shows no value for it, and the matching operation reports that it is not supported. Brightness, color temperature and humidity are fractions from 0 to 1 (shown as percent), temperatures are in °C and illuminance in lux. A device title is the name the bridge reports for the device. Without one, a bridged device takes the product name the bridge reports for it, a part of a bridged device the name of that bridged device, and every other device the name set on the node, else the node's product name. A bridged device without any name of its own takes the bridge's name with its endpoint number ("Living Room Bridge 3"), never the bare bridge name. When devices of one node, or parts of one device, would get the same title from such a fallback, each gets its endpoint number, such as the outlets of a power strip ("Power Strip 1", "Power Strip 2").

### Availability

A node is connected while the server reaches it, and a bridged device while its bridge reports it reachable. While a node or device is not connected, its readings are empty, so automations treat them as unknown; its name and identity stay. The values return as soon as the device reports again. When HomeBlaze loses the connection to the server, every reading is empty until it has connected again, which it tries every `RetryInterval`.

### Raw Matter attributes

Every attribute of every supported cluster is a property of the cluster subject under `Clusters`, in the units of the Matter specification, for example `/Devices/Matter/Nodes[1]/Devices[3]/Clusters[6]/OnOff` (cluster 6 is On/Off). These properties are readable by path in pages and automations, but they are not recorded in the history, not listed in the property panel and not offered to agents: the device classes above own the recorded values. Clusters that a manufacturer defines itself are not shown.

The commands of a cluster are operations of the cluster subject, so even a device without a HomeBlaze class can be controlled: open the cluster in the subject browser and run, for example, `Toggle` on cluster 6. Numbers are entered as plain numbers in the cluster's units. Commands that administer the device or the fabric (commissioning, certificates, network, firmware updates, door lock users and codes) are not offered as operations, and unlocking a door lock or moving a closure (a door, gate, garage door or window) asks for confirmation and cannot be run by agents.

### Events

A `MatterButton` publishes a `ButtonEvent` for each press (`Down`), long press (`Repeat`), release (`Release`) and long release (`LongRelease`), which automations can trigger on. Every other Matter event is published by its cluster subject as its own event type, such as `SwitchMultiPressCompleteEvent` with the number of presses, or `BooleanStateStateChangeEvent`.

## Security

matterjs-server has no authentication: whoever reaches its socket or port controls every device of the fabric. The compose profile therefore opens no port. If you run the server with a `ws://` URL, keep that port on a trusted network. Wi-Fi passwords and Thread datasets are stored by the server, never by HomeBlaze.

## Troubleshooting

- **Status `Error` with a message about the socket**: the `matter` profile is not running, or `data/Matter/Server` is missing or not owned by user 1000, so the server could not create the socket. Run the `install` command of the setup, which also fixes the owner of an existing folder, and check `docker compose --profile matter logs matter-server`. Files the server cannot write, for example because they were created by another user, still need their owner changed.
- **"The Matter server has schema version ..."**: the server is older than matterjs-server 1.6; update the image.
- **Device not found during commissioning**: the device is not in pairing mode, or IPv6 or mDNS does not reach it. The server must run with host networking on the same network as the device.
- **A bridged device shows no values**: the bridge reports it unreachable; check the device in the bridge's own app.

## Design Decisions

### Device classes own the values, raw clusters stay readable

The device classes expose the HomeBlaze interfaces as `[Derived]` `[State]` properties in HomeBlaze units, computed from the generated cluster subjects, which hold every Matter attribute as a tracked property without `[State]`.

- Alternatives: (A) raw properties with `[State]` as well, which records every value twice, under the raw path and the device path, and offers both to agents; (B) only raw cluster subjects, with the HomeBlaze interfaces on the cluster subjects, which spreads one device over several subjects and leaves values in specification units; (C) the chosen design.
- A `[State]` option that shows raw values in a collapsed Diagnostics group of the property panel without recording them was planned and is deferred to issue #1060. Until then raw values are read by path and listed on the Matter page.
- Derived rather than set: the interceptor recalculates a derived property when any property its getter read changes, also on another subject and also when the `Clusters` dictionary is replaced. Applying a raw value is therefore the only write, and clearing raw values while a device is unavailable empties the device values without further code. A device that set its own properties from each cluster update would need a second write path that must be kept in step.

### One light class per Matter light device type

Each Matter light device type (On/Off, Dimmable, Color Temperature and Extended Color Light) has its own class, each adding to the one before it.

- Why: a light offers only the values and operations its type can have, so an on/off light shows no brightness and no brightness operation; one class with every light interface would show empty values and operations that always fail on most lights.

### Endpoint tree

A node's endpoints become devices and parts by the server's endpoint parents: endpoint 0 is the node, an Aggregator that is not also a Bridged Node only groups and is skipped, a Bridged Node is a device named by its Bridged Device Basic Information, and the children of a device are its parts, which take the identity of the bridged device they belong to. Without endpoint parents, an endpoint's parent is the endpoint with the smallest Descriptor PartsList that contains it. The device class follows the endpoint's device types with a fixed priority, and a device whose types or parent change is replaced.

- Alternatives: a flat list of endpoints, which splits a bridged multi-sensor into unrelated sensors and shows aggregators as devices; the PartsList alone, which lists every descendant, not only children.

### Generated operations with deny and confirm lists

Commands become operations of their cluster subject, so devices without a HomeBlaze class stay controllable from the user interface and by agents. A command is an operation when it answers with a status and its fields can be entered in the operation dialog; small integers are entered as plain numbers and checked against their range. A deny list removes the commands that administer the device, the fabric or access, and a confirm list makes unlocking and moving a closure (a door, gate, garage door or window) require a person's confirmation, which also keeps agents from it. Window coverings stay unconfirmed, like the roller shutters of other integrations.

- Alternatives: no generated operations, which leaves unmapped devices unusable without code; operations for every command, which would let agents decommission devices or change door lock codes; an allow list, which would have to grow with every new device type.

### Keys are Matter IDs, manufacturer clusters skipped

Nodes, devices and clusters are keyed by their Matter IDs in the protocol's types: node IDs as `ulong`, because operational node IDs use the full 64-bit range, endpoint numbers as `ushort` and clusters by their full 32-bit ID. Clusters that a manufacturer defines have no generated subject and are not shown in this version (issue #1061); their IDs, which carry the vendor ID in the upper bits, fit the key type, so they can be added later without changing paths.

### One storage folder per subject

The Matter controller keeps its services' data under one folder, `data/Matter`, with one folder per service; the server's data is in `data/Matter/Server`.

- Why: there is room for further services of the controller, such as a Thread border router. Each service gets only its own folder, so the server, which runs as user 1000 with host networking, cannot rename or replace the files of a sibling service; `data/Matter` itself belongs to root.
- Alternatives: (A) `data/Matter` for the server, with sibling services in folders like `data/Thread` beside it, which spreads one subject over several top-level folders; (B) other services nested inside the server's folder, which would give the server control over their files.
- The controller is a single instance per installation, so there is one folder. If several controllers are ever allowed, `data/Matter/<name>/...` would be the extension.

### No discovery and no setup component

There is one controller per installation, created with the default socket, and a Matter device cannot be added without its pairing code anyway. Discovering commissionable devices would show devices that still need their code, so the integration offers commissioning with a code instead.
