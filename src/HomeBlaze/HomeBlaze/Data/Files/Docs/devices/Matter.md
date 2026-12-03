---
title: Matter
icon: Hub
---

# Matter

The Matter integration controls Matter devices on Wi-Fi, Ethernet and Thread. It talks to [matterjs-server](https://github.com/matter-js/matterjs-server), the Matter controller of the Open Home Foundation that Home Assistant uses, which runs as a separate container and owns the Matter fabric, commissioning, secure sessions and subscriptions. HomeBlaze mirrors every commissioned device, maps lights, plugs and sensors to the HomeBlaze interfaces, and keeps every Matter attribute readable by path.

## Setup

### Matter server

The `matter` profile of the [compose file](../administration/installation.md) runs matterjs-server with host networking, which Matter needs for IPv6 link-local addresses and mDNS. The server runs as user 1000 and keeps its fabric, nodes and credentials in `data/Matter/Server`. Create the folder with that owner first; compose does not start the server without it:

```bash
sudo install -d -m 700 -o 1000 -g 1000 data/Matter/Server
docker compose --profile matter up -d
```

With the `updater` profile on, start it as described in [Optional services](../administration/installation.md#optional-services).

The server listens only on the Unix socket `data/Matter/Server/matter.sock`, which HomeBlaze sees as `/data/Matter/Server/matter.sock` through its own `data` mount, so no port is opened on the network. Back up `data/Matter/Server` with the rest of the [data folder](../administration/installation.md#data-folder): it holds the fabric's keys, and without them every device has to be commissioned again.

### Controller

Create a **Matter controller** (group Integrations). There is one per installation.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ServerUrl` | string | `unix:///data/Matter/Server/matter.sock` | The server's socket by its absolute path (`unix:///path`) or WebSocket URL (`ws://host:5580/ws`) |
| `RetryInterval` | TimeSpan | 30 s | Wait before connecting again after a failed or lost connection; zero or less uses the default, and at most about 24.8 days is waited |

```json
{
  "$type": "Namotion.Devices.Matter.MatterController",
  "serverUrl": "unix:///data/Matter/Server/matter.sock",
  "retryInterval": "00:00:30"
}
```

The controller shows its connection (`IsConnected`, `Status`, `StatusMessage`), the server version and whether the server has Bluetooth, Wi-Fi credentials and a Thread dataset. It has its own page, **Matter** in the navigation under the folder that holds it: the nodes with their devices and raw values, the **Add device** panel and the **Wi-Fi and Thread** section. Its widget on a page shows the connection or why there is none, the number of nodes, the server version, what the server can commission with and, while connected with a `ws://` server URL, a link to the server's own dashboard (plain HTTP on the same host and port). On a port other than 5580, the dashboard asks for the WebSocket URL once; the link fills it in, so you only confirm it, and the dashboard remembers it. The dashboard is not linked for the Unix socket, which the browser cannot reach.

### Thread border router

Thread devices need a border router between their network and yours. The border routers of Apple and Google do not hand out the dataset that adding a new device needs, so with those, add the device there first and share it with a pairing code. To add Thread devices yourself, run an OpenThread Border Router with the `thread` profile and a Thread USB stick. HomeBlaze then creates the Thread network and stores its dataset in the Matter server, without any further step.

#### Prepare the stick

The compose file is set up for the Home Assistant Connect ZBT-2, at 460800 baud. The stick needs Thread firmware (OpenThread RCP) and can come with Zigbee firmware instead; it cannot run both. HomeBlaze does not flash sticks. Flash it once, with nothing else using it (`docker compose --profile thread stop thread`) and without unplugging it. An interrupted flash can leave it unusable until it is recovered.

- In a Chromium-based browser such as Chrome or Edge, open the [ZBT-2 page of the Open Home Foundation toolbox](https://toolbox.openhomefoundation.org/home-assistant-connect-zbt-2/), choose **Install firmware** and then the Thread firmware.
- Or on the command line, with Python 3.11 or newer. The firmware below is the version the border router image was tried with. Check the device path first: other sticks, such as a Z-Wave stick, look alike under `/dev/ttyACM*`, so always use the path under `/dev/serial/by-id`.

```bash
ls /dev/serial/by-id/
python3 -m venv flasher && flasher/bin/pip install universal-silabs-flasher==1.3.0
curl -LO https://github.com/NabuCasa/silabs-firmware-builder/releases/download/v2026.02.23/zbt2_openthread_rcp_2.7.2.0_GitHub-fb0446f53_gsdk_2025.6.2.gbl
echo "431500fd4399a45c8a7910262762562fa13ae02fe18b546531a3c2d14fc39d96  zbt2_openthread_rcp_2.7.2.0_GitHub-fb0446f53_gsdk_2025.6.2.gbl" | sha256sum -c
flasher/bin/universal-silabs-flasher --device /dev/serial/by-id/usb-Nabu_Casa_ZBT-2_XXXX-if00 flash --profile zbt2 \
  --firmware zbt2_openthread_rcp_2.7.2.0_GitHub-fb0446f53_gsdk_2025.6.2.gbl
```

Continue only when `sha256sum` says `OK`, and replace `XXXX` with your stick's serial number. To see which firmware a stick has, without changing it, run `flasher/bin/universal-silabs-flasher --device <path> --probe-methods "spinel:460800,ezsp:460800" probe`: `spinel` is Thread and `ezsp` is Zigbee.

#### Start the border router

Read [Effects on the host](#effects-on-the-host) first, because the service uses the host's network.

**While the service runs, never unplug or plug in this stick or any other USB serial stick, such as a Z-Wave or Zigbee stick.** The container keeps the device number its stick had when the container started. After some errors the border router starts again inside the running container with that number, which can by then belong to another stick, and it would open that one. Before you change a stick, run `docker compose --profile thread stop thread`. If a stick reconnected by itself, stop the service at once. Then check with `ls -l /dev/serial/by-id/` that the path in `THREAD_RADIO` exists and is the Thread stick, and start the service with `docker compose --profile thread up -d thread`. Docker looks up the path again at each start of the container.

Create the border router's folder, put the stick's path and the host's LAN interface, the name after `dev` in the output of `ip route show default`, into `.env` next to the compose file, and start the service:

```bash
sudo install -d -m 700 data/Matter/Thread
echo "THREAD_RADIO=/dev/serial/by-id/usb-Nabu_Casa_ZBT-2_XXXX-if00" >> .env
echo "THREAD_INTERFACE=eth0" >> .env
docker compose --profile matter --profile thread up -d
```

`data/Matter/Thread` holds the network's keys and the socket of the REST API, so only root may open it; the service makes root its owner at each start. Compose does not create it: without it, the service does not start. If `.env` sets `COMPOSE_PROFILES`, add `matter,thread` to it and run `docker compose up -d` instead, since `--profile` replaces that list. Then set the controller's **Thread border router URL** to `unix:///data/Matter/Thread/otbr.sock`.

HomeBlaze checks the border router when it starts, when the Matter server connects, when the settings change and every 30 seconds:

| Situation | What HomeBlaze does |
|---|---|
| Neither the border router nor the Matter server has a Thread network | Asks the Matter server for all its networks and then creates one on channel 15, named `HomeBlaze-` and four hex digits, turns it on and stores its dataset in the Matter server. The border router creates the keys. |
| The border router has a network | Never changes it. Stores its dataset in the Matter server, in an entry of its own, when the server connects, when the dataset changes and when the entry is missing or names another network. |
| The border router has no network, but the Matter server has any Thread network, in its default entry, a named entry or an entry of HomeBlaze | Changes nothing and says so, because your devices can be in that network and the Matter server can have the last copy of its keys. See [Troubleshooting](#troubleshooting). |
| The border router has no network, and the Matter server is not connected or cannot be asked for its networks | Changes nothing and tries again. An error of a connected server is shown. |
| Thread is turned off although there is a network | Says so. HomeBlaze turns on only a network it just created, because someone may have turned off another one on purpose. |
| The border router cannot be reached or is restarting | Shows why and what to check, and tries again. The Matter server keeps the dataset. |

HomeBlaze stores the border router's dataset in the Matter server under the name `homeblaze-thread-` and the network's extended PAN ID, which the page shows as **Matter server entry**. It never writes the server's default entry or an entry it did not create, and adds a device over Bluetooth with its own entry, so adding a Thread device over Bluetooth needs the border router to be reachable and its dataset to be stored. Until the entry is written, a device whose code also names the network, and a manual code, are added on the network only. A code that names only Bluetooth is refused while the server's default entry holds a dataset, because a Thread device would join that network; without a default dataset it is added without an entry, so a Wi-Fi device still works and a Thread device finds no network. Other programs that add a device through the same Matter server without naming an entry use the default entry, which HomeBlaze leaves as it is. HomeBlaze never removes an entry, so the Matter server keeps one for each network the border router ever had, with its keys.

While the URL is set, the border router's dataset always wins: the page shows the border router in place of the dataset field, and HomeBlaze rejects a dataset set by hand. Remove the URL and save to set one by hand. The server URL and the border router URL take effect together, when the settings are saved and applied, so a dataset does not go to the server of other settings. Only two saves at nearly the same moment can combine a URL of each until the second one is applied. The Matter server never returns a dataset, so HomeBlaze compares the border router's with what it last stored during the current connection, and the server's entry with the border router's network by the extended PAN ID. HomeBlaze overwrites its own entry whenever the border router's dataset changes, and when the entry is missing or names another network, also when another program wrote into it. A dataset of the same network that another program writes into HomeBlaze's entry is noticed only when the Matter server connects again.

HomeBlaze asks the Matter server for its networks directly before it creates one, but the question and the creation are two steps on two servers. If another program gives the Matter server its first Thread network in between, or the connection is lost or the settings are applied after the question was answered, the network may still be created. HomeBlaze then stores its dataset in its own entry beside the other network. Nothing is replaced, but the Matter server then has two networks, and devices that HomeBlaze adds join the new one. So do not set up Thread with another program, or change the settings, while HomeBlaze creates its first network.

The page and the widget show whether the border router is connected. The page also shows the network name, the Matter server entry, the stick's firmware version and what to check when something is wrong. HomeBlaze cannot detect wrong firmware on the stick: it only sees that the border router does not answer, which can have other causes too. The dataset and its keys are never shown, logged or stored by HomeBlaze.

#### Effects on the host

The border router needs the host's network and the `NET_ADMIN` capability, so use a host you trust with that.

- **Firewall.** On start, it adds IPv6 rules for its Thread interface `wpan0`: a chain `OT_FORWARD_INGRESS` that filters forwarded traffic into Thread, and a rule in `DOCKER-USER` (or `FORWARD`) that accepts traffic from Thread to the LAN interface. The compose file turns off the IPv4 rules of the image. A normal stop removes the rules. After a forced kill, also the one when a stop takes longer than 30 seconds, they remain until the next normal stop of the service or a host restart. To remove them, start the service and stop it normally.
- **Network announcements.** It sends IPv6 router advertisements on the LAN, with a route to the Thread network and, when the LAN has no suitable IPv6 prefix of its own, also a local one (ULA) from which every device can take an address. They do not offer it as default gateway, unless another program on the host already announces one, which they then repeat. It announces itself and the Thread devices over mDNS.
- **IPv6 forwarding.** HomeBlaze and the compose file never change it. The Matter server runs on the same host, so its traffic to Thread devices does not need to be forwarded. Other controllers on the LAN, such as Apple Home with a shared device, and further border routers of the same network need it: `net.ipv6.conf.all.forwarding=1`. matterjs-server advises to keep it off, because the host then notices a lost border router on another host more slowly. With forwarding on:
  - The host forwards IPv6 between all its interfaces unless a firewall denies it. Docker adds its deny policy only when it turns forwarding on itself, so set up a firewall first.
  - **NetworkManager** handles router advertisements itself and sets `accept_ra` to 0; leave `accept_ra` alone. Use version 1.42 or newer.
  - **systemd-networkd** also handles router advertisements itself; leave `accept_ra` alone. When forwarding is turned on in its own settings (`IPForward=` up to version 255, `IPv6Forwarding=` since 256), it ignores router advertisements by default, and the host can lose its IPv6 connection. Set `IPv6AcceptRA=yes` for the interface first.
  - **Without either of them**, the kernel ignores router advertisements once forwarding is on, unless `net.ipv6.conf.<interface>.accept_ra=2` is set. Set it first. Add `net.ipv6.conf.<interface>.accept_ra_rt_info_max_plen=64` to use the routes of other border routers.

#### Remove it

1. Remove each Thread device in HomeBlaze, while the border router still runs.
2. Remove the **Thread border router URL** from the controller.
3. Run `docker compose --profile thread stop thread`, then `docker compose --profile thread rm thread`. A normal stop also removes the firewall rules.
4. Remove `THREAD_RADIO` and `THREAD_INTERFACE` from `.env`, and `thread` from `COMPOSE_PROFILES`. Undo any change to forwarding, `accept_ra` or the network manager.
5. `data/Matter/Thread` holds the keys of the network. Delete the folder only when you no longer need that network. The Matter server keeps HomeBlaze's entries with their keys in `data/Matter/Server`; to start Matter over, delete only `data/Matter/Server`, never all of `data/Matter`.

### Development

The Aspire AppHost has no Thread border router, see [Design Decisions](#the-border-router-runs-only-with-compose). It starts matterjs-server when `AppHost:Matter` is `true` (for example `dotnet run --project src/HomeBlaze/HomeBlaze.AppHost -- --AppHost:Matter=true`). It uses host networking, which Docker supports on Linux only, and listens on `127.0.0.1:5580`; set the controller's `ServerUrl` to `ws://localhost:5580/ws`.

## Adding Devices

On the Matter page, enter the device's QR code payload (`MT:...`, the text of the QR code) or its 11- or 21-digit manual pairing code in **Add device** and select **Add device**. The panel first shows what the code says: the vendor and product IDs and how the device can be found, which a manual code does not say. Commissioning can take a few minutes, during which the panel shows a progress bar; the server gives up by itself when it finds no device, by default after 3 minutes. **Cancel** only stops waiting: the server has no way to stop commissioning, so the device can still appear. The new node appears in the list marked **New** and opens.

The controller's **Commission device** operation does the same from the subject browser, and agents can run it with a code you give them.

- A device that is already on your network, such as a device shared from Apple Home, Google Home or Alexa, or a bridge, is found on the network. In the other ecosystem, choose the option that turns on pairing mode or shares the device with another controller, and use the code it shows.
- A new Wi-Fi or Thread device is commissioned over Bluetooth, which needs a Bluetooth adapter on the server (uncomment the Bluetooth lines of the compose service: the D-Bus mount, `BLUETOOTH_ADAPTER` and `NOBLE_BINDINGS: dbus`, which makes the server use the adapter through BlueZ) and the Wi-Fi credentials or the Thread dataset that the server hands to the device. When a QR code names only Bluetooth and one of them is missing, the panel says so, offers to set them and does not start.
- A QR code that names neither Bluetooth nor the network, such as one that names only the device's own Wi-Fi access point, cannot be used: the server does not commission through that access point, so the panel and the operation say so and do not start.
- A manual code does not say how the device can be found, so the server tries Bluetooth when it has an adapter.

The panel and the operation report a failure in plain words, such as "The pairing code is not valid.", "No device found. Is it in pairing mode and on the same network?" or "The device rejected the pairing code."; the log holds the server's technical error.

### Wi-Fi and Thread credentials

A Wi-Fi or Thread device added over Bluetooth gets the network to join from the Matter server: a Wi-Fi device the Wi-Fi network name (SSID) and password, a Thread device the Thread network's active operational dataset. Set them in the **Wi-Fi and Thread** section of the Matter page before you add such a device. The dataset is the hex text a Thread border router exports, for example `ot-ctl dataset active -x` on an OpenThread Border Router; spaces and line breaks are removed. The values go to the server, which stores them; HomeBlaze stores neither, and the page header shows only whether each is set. With a [Thread border router](#thread-border-router), HomeBlaze stores the border router's dataset in its own entry and the field is not shown.

### Philips Hue Bridge

1. In the Hue app, open Settings, then Matter (the bridge must have firmware with Matter support), and add a smart home controller. The app shows a setup code.
2. Enter that code in **Add device** on the Matter page.
3. The bridge appears as a node; each Hue light becomes the light class of its Matter device type, such as a `MatterExtendedColorLight` with on/off, brightness, color temperature and color for a color bulb, and Hue sensors become sensor devices. Names come from the Hue app.

### Removing a device

Select the node on the Matter page and select **Remove**, or use the node's Delete button in the subject browser. Both run **Remove**, which decommissions the device and removes it from the server, and the node leaves the list once the server reports it removed. It asks for confirmation, and agents cannot run it.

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

A node is connected while the server reaches it, and a bridged device while its bridge reports it reachable. While a node or device is not connected, its readings are empty, so automations treat them as unknown; its name and identity stay. The values return as soon as the device reports again. When HomeBlaze loses the connection to the server, every reading is empty until it has connected again, which it tries every `RetryInterval`. A command or operation that waits while the connection ends fails with "The connection to the Matter server was closed." after a configuration change or shutdown, or "The connection to the Matter server was lost." otherwise.

### Raw Matter attributes

Every attribute of every supported cluster is a property of the cluster subject under `Clusters`, in the units of the Matter specification, for example `/Devices/Matter/Nodes[1]/Devices[3]/Clusters[6]/OnOff` (cluster 6 is On/Off). These properties are readable by path in pages and automations, but they are not recorded in the history, not listed in the property panel and not offered to agents: the device classes above own the recorded values. The Matter page lists them: select a node, then a cluster of the node or of one of its devices, and its values show in the units of the specification, as they change. Lists show their items and structs their fields with the names the server uses, such as `[{deviceType: 256, revision: 1}]`, an enum shows its name with its number, such as `Toggle (2)`, and the lists of attribute, command, event and cluster IDs and the vendor and product IDs show in hex, such as `[0x0000, 0x4001]` or `0xFFF1`. Clusters that a manufacturer defines itself are not shown.

The commands of a cluster are operations of the cluster subject, so even a device without a HomeBlaze class can be controlled: open the cluster in the subject browser and run, for example, `Toggle` on cluster 6. Numbers are entered as plain numbers in the cluster's units. Commands that administer the device or the fabric (commissioning, certificates, network, firmware updates, door lock users and codes) are not offered as operations, and unlocking a door lock or moving a closure (a door, gate, garage door or window) asks for confirmation and cannot be run by agents.

### Events

A `MatterButton` publishes a `ButtonEvent` for each press (`Down`), long press (`Repeat`), release (`Release`) and long release (`LongRelease`), which automations can trigger on. Every other Matter event is published by its cluster subject as its own event type, such as `SwitchMultiPressCompleteEvent` with the number of presses, or `BooleanStateStateChangeEvent`.

## Security

matterjs-server has no authentication: whoever reaches its socket or port controls every device of the fabric. The compose profile therefore opens no port. If you run the server with a `ws://` URL, keep that port on a trusted network. Wi-Fi passwords and Thread datasets are stored by the server, never by HomeBlaze. The mode 700 of `data/Matter/Server` keeps other local users out, but a host user with uid 1000 can read the fabric's keys and use the socket.

The REST API of the Thread border router has no authentication either, returns the keys of the Thread network and can change or delete the network, so access to it is access to the network. It also allows requests from every website (`Access-Control-Allow-Origin: *`), so even when it listens only on `127.0.0.1`, a website opened in a browser on that host may be able to read the keys. The compose file therefore lets it listen only on a Unix socket in `data/Matter/Thread`, which only root can open, and turns off the border router's web interface, which has no login. The HomeBlaze container runs as root and sees that folder; the Matter server does not. Whoever can read a backup of `data/Matter` has the keys too, also those of earlier networks in the Matter server's entries. Use an `http://` URL only for a border router on a network you trust completely: the keys are sent unencrypted. Creating a network needs OpenThread Border Router v2026.09.0 or newer, because older versions ignore the condition that protects an existing network. With them, the protection against overwriting a network is not guaranteed, and HomeBlaze does not check the version.

## Troubleshooting

- **"bind source path does not exist" when starting the profile**: `data/Matter/Server` is missing; create it with the setup command.
- **"The socket ... does not exist. Start the Matter server (compose profile "matter")."**: the server is not running, or `data/Matter/Server` is not owned by user 1000, so it cannot create the socket. Start the profile with `docker compose --profile matter up -d`, fix the owner with `sudo chown -R 1000:1000 data/Matter/Server`, and check `docker compose --profile matter logs matter-server`.
- **"The Matter server has schema version ..."**: the server is older than matterjs-server 1.6; update the image.
- **Device not found during commissioning**: the device is not in pairing mode, or IPv6 or mDNS does not reach it. The server must run with host networking on the same network as the device.
- **"bind source path does not exist" when starting the `thread` profile**: `data/Matter/Thread` is missing; create it with the command in [Start the border router](#start-the-border-router).
- **"The Thread border router cannot be reached"**: look at `docker compose --profile thread logs thread`. Check that the container runs, that the stick is plugged in at the path in `THREAD_RADIO` and that it has Thread firmware, see [Prepare the stick](#prepare-the-stick). Stop the service before you unplug or plug in any USB serial stick, see [Start the border router](#start-the-border-router). Docker reporting the missing device `/dev/homeblaze-thread-needs-THREAD_RADIO` means that `THREAD_RADIO` is not set.
- **The border router asks for `THREAD_INTERFACE`**: set the LAN interface of the host in `.env`, for example `eth0`.
- **"The border router has no Thread network, but the Matter server has the dataset of one"**: `data/Matter/Thread` was lost, or the Matter server has a network of another border router or program. To keep the network your devices are in, stop the `thread` service, restore `data/Matter/Thread` from a backup and start the service again. HomeBlaze cannot restore it for you: the Matter server keeps the old network's entry, but never returns its dataset. If another border router still has that network and can export its dataset, you can also join it, so the network has two border routers: `docker compose --profile thread exec thread bash -c 'read -rsp "Dataset: " dataset && ot-ctl dataset set active "$dataset"'` asks for the dataset without showing it on the screen or storing it in the shell history; while the command runs, the dataset is one of its arguments, which every local user of the host can read (`/proc/<pid>/cmdline`). Then `docker compose --profile thread restart thread` turns Thread on. HomeBlaze never removes the old entry, so it never creates a network by itself again on this Matter server. Only when you no longer need the old network, give the border router a new one by hand with `docker compose --profile thread exec thread bash -c 'ot-ctl dataset init new && ot-ctl dataset commit active'` and then the same restart. HomeBlaze then stores the new dataset in an entry of its own and keeps the old entry; devices of the old network have to be reset and added again.
- **"The Thread network of the border router has not been passed to the Matter server yet"** or **"is not on the Matter server"**: a device whose code names only Bluetooth can be added only after HomeBlaze stored the border router's dataset, because the Matter server's default entry holds another dataset and a Thread device would join that network. This also stops a Wi-Fi device. Wait until the page shows the border router connected and a Matter server entry; the second message names what is wrong with the border router. A device that is also on the network, and a manual code, are added on the network meanwhile.
- **"The Matter server could not be asked for its Thread networks"**: HomeBlaze creates no network until the server answers. Check `docker compose --profile matter logs matter-server`.
- **"Thread is turned off on the border router"**: run `docker compose --profile thread restart thread`.
- **The host loses its IPv6 connection after forwarding was turned on**: see [Effects on the host](#effects-on-the-host).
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

A node's endpoints become devices and parts by the server's endpoint parents: endpoint 0 is the node, an Aggregator that is not also a Bridged Node only groups and is skipped, a Bridged Node is a device named by its Bridged Device Basic Information, and the children of a device are its parts, which take the identity of the bridged device they belong to. Without endpoint parents, an endpoint's parent is the endpoint with the smallest Descriptor PartsList that contains it. Parents that form a cycle are malformed; the tree breaks the cycle by making an endpoint whose parent is not placed yet a top-level device, so the rest of the node still shows. The device class follows the endpoint's device types with a fixed priority, and a device whose types or parent change is replaced.

- Alternatives: a flat list of endpoints, which splits a bridged multi-sensor into unrelated sensors and shows aggregators as devices; the PartsList alone, which lists every descendant, not only children.

### Generated operations with deny and confirm lists

Commands become operations of their cluster subject, so devices without a HomeBlaze class stay controllable from the user interface and by agents. A command is an operation when it answers with a status and its fields can be entered in the operation dialog; small integers are entered as plain numbers and checked against their range. A deny list removes the commands that administer the device, the fabric or access, and a confirm list makes unlocking and moving a closure (a door, gate, garage door or window) require a person's confirmation, which also keeps agents from it. Window coverings stay unconfirmed, like the roller shutters of other integrations.

- Alternatives: no generated operations, which leaves unmapped devices unusable without code; operations for every command, which would let agents decommission devices or change door lock codes; an allow list, which would have to grow with every new device type.

### Keys are Matter IDs, manufacturer clusters skipped

Nodes, devices and clusters are keyed by their Matter IDs in the protocol's types: node IDs as `ulong`, because operational node IDs use the full 64-bit range, endpoint numbers as `ushort` and clusters by their full 32-bit ID. Clusters that a manufacturer defines have no generated subject and are not shown in this version (issue #1061); their IDs, which carry the vendor ID in the upper bits, fit the key type, so they can be added later without changing paths.

### One storage folder per subject

Each container of the Matter controller keeps its data in its own folder under `data/Matter`: the server's is `data/Matter/Server` and the Thread border router's `data/Matter/Thread`.

- Why: one folder per subject; each container mounts only its own folder, so the Matter server cannot reach the border router's keys.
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

Leaving the page stops the wait as Cancel does. The commissioned node is found by the node ID that commissioning returns, so it is marked and opened when its `node_added` event arrives, before or after the answer.

- Alternatives: no Cancel, which leaves the panel waiting for up to 3 minutes; hiding the node that appears after a cancel, which would hide a device the fabric now holds.

### The border router's dataset wins, in an entry of its own

Each time the settings are applied, the server URL and the border router URL become one session that does not change, with the connection made for it. The next apply ends it at once, before the new one is used. Everything that reads the border router and writes to the Matter server belongs to one session. With a border router URL, HomeBlaze always stores the border router's dataset in the Matter server, in its own named entry, and a dataset cannot be set by hand. It names that entry when it adds a device over Bluetooth. HomeBlaze sends the dataset once per connection, whenever its hash changes and when its entry is missing or names another network, and it keeps only the hash, in memory. HomeBlaze checks on a timer rather than on every change of the server, so a change of another client is noticed at the next check.

- Why an entry of its own: the default entry can be the only copy of the keys of a network that another program set up. Writing only HomeBlaze's entry means that a mistake can at worst add a network, never replace one.
- Alternatives: the default entry, which commissioning uses without naming one, but which would replace the network of another program and, after a refused creation, the last copy of the keys of your devices; reading the URLs when they are needed, where a save that has changed only one of them, or both but not applied them yet, pairs a border router with the wrong server; the manual dataset wins, which cannot be told apart from an earlier automatic one without storing which network HomeBlaze set; only comparing the network in the server's summary, which misses changed keys of the same network; removing the entries of old networks, which could delete the last copy of keys that devices still use.

### A network is created only where none is known

HomeBlaze creates a network only when neither the border router nor the Matter server has one, in any entry, also one of its own. It asks the Matter server for all its Thread entries directly before it creates one, because what the server said earlier can be outdated, and creates nothing when the server cannot be asked or its connection changed meanwhile. The two servers cannot be changed in one step, so the short time between the answer and the creation remains; a network created then only adds an entry, see [Start the border router](#start-the-border-router). The border router checks `If-None-Match: *` and writes in one step, so of two controllers that start together, one creates the network and the other uses it; an answer of 412 or 409 makes HomeBlaze read the network again instead of writing again. HomeBlaze turns on only the network whose creation it just sent, which it recognizes by its random name, also when the answer was lost.

- Alternatives: also creating one when the server has a dataset, as Home Assistant can, because it stores the datasets and can give the border router the known one, while the Matter server never returns its dataset, so a new network would leave your devices behind when only `data/Matter/Thread` was lost; turning on every network, which overrides someone who turned Thread off on purpose; a button, which the safe case does not need.

### The REST API listens on a Unix socket

The border router's REST API listens only on a socket in `data/Matter/Thread`, which only root can open, as the Matter server's WebSocket does in `data/Matter/Server`.

- Alternatives: `127.0.0.1`, which the HomeBlaze container cannot reach and which a website in a browser on the host may read, because the API allows every origin; the gateway address of a Docker network with a pinned subnet, which needs a free subnet on every host, fails when the service starts before that network has its address, and which containers of other networks and, depending on routes and firewall, devices of the LAN may reach, because the host answers on it; a published port or all addresses, which gives the LAN the keys; a proxy with a password, which adds a service and a secret.

### No IPv4 firewall rules

The compose file replaces the image's `iptables` command with `/bin/false` before it starts, so the image adds no IPv4 rules to the host, and keeps `ip6tables`, which its Thread filter needs. The image's rules accept all forwarded IPv4 traffic to and from the LAN interface. Docker 29 drops traffic from the LAN to its protected bridge networks before these rules, but the rules get past the deny policy of forwarded traffic for every other interface, such as VPNs, virtual machines and further network cards. They exist for IPv4 access of Thread devices (NAT64), which Matter does not need and which does not work without them. The image version is pinned, and replacing it needs the same check again.

- Alternatives: `OTBR_NFTABLES=1`, which still adds both rules and, because the image is built without that backend, loses the Thread filter; a narrower rule, which has nothing to allow; a copy of the start script, which has to be kept in step with the image; an own network for the border router with macvlan, which keeps all rules, forwarding and announcements off the host but needs an Ethernet interface, free addresses on the LAN and the Matter server on that network too, because the host cannot reach it, and which could not be tested.

### The border router runs only with compose

The Aspire AppHost does not start a border router. It would need a stick, change the host's firewall and announce routes on the LAN each time the AppHost starts, also on a developer's computer. For development, set the controller's URL to any border router you already run.

- Alternatives: an AppHost option as for the Matter server, which needs no stick and changes neither firewall nor routes.

### HomeBlaze does not flash sticks

Flash the stick with the web flasher or the command line.

- Why: flashing needs access to the stick, which the border router holds, and control over the border router's container, which the HomeBlaze container does not have and should not get, because it would be close to control over the host. Operations can be reachable over MCP, and HomeBlaze has no login. A failed flash can leave a stick unusable until it is recovered, and flashing is needed very rarely.
- Alternatives: an operation that stops the border router and flashes the stick; a separate flashing service, which still needs the stick and a way to be started from HomeBlaze.
