---
title: Matter
icon: Hub
---

# Matter

The Matter integration controls Matter devices on Wi-Fi, Ethernet and Thread. It talks to [matterjs-server](https://github.com/matter-js/matterjs-server), the Matter controller of the Open Home Foundation that Home Assistant uses, which runs as a separate container and owns the Matter fabric, commissioning, secure sessions and subscriptions. HomeBlaze mirrors every commissioned device, maps lights, plugs and sensors to the HomeBlaze interfaces, and keeps every Matter attribute readable by path.

## Setup

### Platforms

| Platform | Matter server | Thread border router | Status |
|---|---|---|---|
| Linux | compose profile `matter` | compose profile `thread` | Supported and tested |
| macOS | matterjs-server run with Node | OpenThread Border Router installed natively | Supported upstream, not tested with HomeBlaze |
| Windows | on a Linux machine or a Mac | on a Linux machine or a Mac | HomeBlaze only; neither matterjs-server nor the border router supports Windows |

matterjs-server supports only recent 64-bit Linux and macOS 14 or newer, see its [OS requirements](https://github.com/matter-js/matterjs-server/blob/main/docs/os_requirements.md); Bluetooth commissioning works on both. On macOS, run matterjs-server 1.5.0 or newer with Node as its [README](https://github.com/matter-js/matterjs-server#readme) describes, and set the controller's `ServerUrl` to `ws://localhost:5580/ws`. OpenThread Border Router installs natively on macOS as its [README](https://github.com/openthread/ot-br-posix/blob/v2026.12.0/README.md#getting-started) describes; set the controller's **Thread border router URL** to its REST API, `http://127.0.0.1:8081` by default, which has no login and returns the network's keys (see [Security](#security)). On Windows, run the server and the border router on a Linux machine or a Mac and set `ServerUrl` to `ws://<host>:5580/ws` and the Thread border router URL to its REST API, on a trusted network only (see [Security](#security)), or add the devices in another ecosystem and share them to HomeBlaze with a pairing code. A `unix://` URL, the default included, is a configuration error on Windows, for the server and the border router alike: for the server the controller's status explains it, for the border router the settings field and the border router's problem on the Matter page. Docker Desktop on macOS and Windows cannot use the compose profiles: it runs containers in a virtual machine, so host networking does not reach the LAN, which Matter needs (see [Matter server](#matter-server)).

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
| `ThreadBorderRouterUrl` | string | none | The REST API of the [Thread border router](#thread-border-router): its socket by its absolute path (`unix:///data/Matter/Thread/otbr.sock` with the compose profile), not on Windows, or its address (`http://host:8081`, or `https://host`) without a path, user, query or fragment. Empty for no border router |

```json
{
  "$type": "Namotion.Devices.Matter.MatterController",
  "serverUrl": "unix:///data/Matter/Server/matter.sock",
  "retryInterval": "00:00:30",
  "threadBorderRouterUrl": "unix:///data/Matter/Thread/otbr.sock"
}
```

The controller shows its connection (`IsConnected`, `Status`, `StatusMessage`), the server version and whether the server has Bluetooth, Wi-Fi credentials and a Thread dataset. It has its own page, **Matter** in the navigation under the folder that holds it: the nodes with their devices and raw values, the **Add device** panel and the **Wi-Fi and Thread** section. Its widget on a page shows the connection or why there is none, the number of nodes, the server version, what the server can commission with and, while connected with a `ws://` server URL, a link to the server's own dashboard (plain HTTP on the same host and port). On a port other than 5580, the dashboard asks for the WebSocket URL once; the link fills it in, so you only confirm it, and the dashboard remembers it. The dashboard is not linked for the Unix socket, which the browser cannot reach. Saving the controller with a changed `ServerUrl` or `ThreadBorderRouterUrl` closes the connection and connects with the new URLs; saving it with only a changed `RetryInterval`, or unchanged, keeps a running connection. Surrounding spaces in the border router URL do not count as a change, and an empty one means none. Either way a wait before the next attempt ends, so saving after a lost connection connects again at once. The controller connects, also after a lost connection, only with the URLs that were saved last or read at the start: a URL that is changed without saving, for example by an agent, is not used until it is saved.

### Thread border router

Thread devices need a border router between their network and yours. The border routers of Apple and Google do not hand out the dataset that adding a new device needs, so with those, add the device there first and share it with a pairing code. To add Thread devices yourself, run an OpenThread Border Router with the `thread` profile and a Thread USB stick. HomeBlaze then creates the Thread network and stores its dataset in the Matter server, without any further step.

#### Prepare the stick

The compose file is set up for the Home Assistant Connect ZBT-2, at 460800 baud. The stick needs Thread firmware (OpenThread RCP) and can come with Zigbee firmware instead; it cannot run both. HomeBlaze does not flash sticks. Flash it once, with nothing else using it (`docker compose --profile thread stop thread`) and without unplugging it. An interrupted flash can leave it unusable until it is recovered.

- In a Chromium-based browser such as Chrome or Edge, open the [ZBT-2 page of the Open Home Foundation toolbox](https://toolbox.openhomefoundation.org/home-assistant-connect-zbt-2/), choose **Install firmware** and then the Thread firmware.
- Or on the command line, with Python 3.11 or newer (Ubuntu 22.04 has 3.10, so use the browser flasher there) and its `venv` module, which Debian, Ubuntu and Raspberry Pi OS install with the package `python3-venv`. The firmware below is the version the border router image was tried with. Check the device path first: other sticks, such as a Z-Wave stick, look alike under `/dev/ttyACM*`, so always use the path under `/dev/serial/by-id`.

```bash
ls /dev/serial/by-id/
sudo apt install python3-venv
python3 -m venv flasher && flasher/bin/pip install universal-silabs-flasher==1.3.0
curl -LO https://github.com/NabuCasa/silabs-firmware-builder/releases/download/v2026.02.23/zbt2_openthread_rcp_2.7.2.0_GitHub-fb0446f53_gsdk_2025.6.2.gbl
echo "431500fd4399a45c8a7910262762562fa13ae02fe18b546531a3c2d14fc39d96  zbt2_openthread_rcp_2.7.2.0_GitHub-fb0446f53_gsdk_2025.6.2.gbl" | sha256sum -c
flasher/bin/universal-silabs-flasher --device /dev/serial/by-id/usb-Nabu_Casa_ZBT-2_XXXX-if00 flash --profile zbt2 \
  --firmware zbt2_openthread_rcp_2.7.2.0_GitHub-fb0446f53_gsdk_2025.6.2.gbl
```

Continue only when `sha256sum` says `OK`, and replace `XXXX` with your stick's serial number. To see which firmware a stick has, without changing it, run `flasher/bin/universal-silabs-flasher --device <path> --probe-methods "spinel:460800,ezsp:460800" probe`: `spinel` is Thread and `ezsp` is Zigbee.

#### Start the border router

Read [Effects on the host](#effects-on-the-host) first, because the service uses the host's network.

**Never unplug or plug in a USB serial stick while the service runs.** The container keeps the device number its stick had at the start and can later open another stick under that number. Stop the service first (`docker compose --profile thread stop thread`), and before you start it again, check with `ls -l /dev/serial/by-id/` that `THREAD_RADIO` is the Thread stick.

Put the stick's path into `.env` next to the compose file and start the service:

```bash
echo "THREAD_RADIO=/dev/serial/by-id/usb-Nabu_Casa_ZBT-2_XXXX-if00" >> .env
docker compose --profile matter --profile thread up -d
```

`data/Matter/Thread` holds the network's keys and the socket of the REST API, so only root may open it; the service creates it and makes root its owner with mode 700 at each start. If `.env` sets `COMPOSE_PROFILES`, add `matter,thread` to it and run `docker compose up -d` instead, since `--profile` replaces that list.

HomeBlaze names the network it creates `HomeBlaze-` and its PAN ID in four hex digits, such as `HomeBlaze-BD71`; it picks the PAN ID at random, so that networks nearby are unlikely to have the same one. Optionally, give the network a name of your own instead, only while the border router has no network: replace `MyHome` with a name of up to 16 characters without spaces and run the commands below. They stop when the border router already has a network or when a step fails. HomeBlaze then uses that network, and offers no way to rename it later.

```bash
docker compose --profile thread exec thread bash -c '
ok() { ot-ctl "$@" | grep -q "^Done" || { echo "Stopped: ot-ctl $* failed." >&2; exit 1; }; }
if ot-ctl dataset active | grep -q "^Done"; then echo "Stopped: the border router already has a network." >&2; exit 1; fi
ok dataset init new
ok dataset networkname MyHome
ok dataset channel 15
ok dataset commit active
ok ifconfig up
ok thread start'
docker compose --profile thread exec thread ot-ctl networkname
```

The last command prints the network's name. Then, in the controller's settings, select **Use the compose file's border router** below **Thread border router URL**, which sets it to `unix:///data/Matter/Thread/otbr.sock`, and save.

The border router connects the Thread network to the host's LAN interface of the default route, the name after `dev` in the output of `ip route show default` (or of `ip -6 route show default` on a host without IPv4), and `docker compose --profile thread logs thread` names it after `Infra link selected`. When that is not the LAN, such as on a host with more than one network or with a VPN interface like `wg0` or `tun0` as its default route, set the LAN interface in `.env`, such as `THREAD_INTERFACE=eth1`.

HomeBlaze checks the border router while it is connected to the Matter server: when it connects, when the settings are saved and every 30 seconds. Saving a changed **Thread border router URL** or `ServerUrl` connects to the Matter server again, so both always belong together; a save that changes neither keeps the connection. A URL that is changed but not saved, for example by an agent, has no effect until it is saved, also not when the controller connects again after a lost connection. While the Matter server is not connected, the border router is not checked and the page shows its state as unknown.

| Situation | What HomeBlaze does |
|---|---|
| Neither the border router nor the Matter server has a Thread network | Asks the Matter server for all its networks and then creates one on channel 15, named `HomeBlaze-` and four hex digits, stores its dataset in the Matter server and then turns it on. The border router creates the keys. |
| The border router has a network | Never changes it. Stores its dataset in the Matter server, in an entry of its own, when the server connects, when the dataset changes and when the entry is missing or names another network. |
| The border router has no network, but the Matter server has any Thread network, in its default entry, a named entry or an entry of HomeBlaze | Changes nothing and says so, because your devices can be in that network and the Matter server can have the last copy of its keys. See [Troubleshooting](#troubleshooting). |
| The border router has no network, and the Matter server cannot be asked for its networks | Changes nothing and tries again. An error of the server is shown. |
| Thread is turned off although there is a network | Says so, unless it is the network HomeBlaze asked this border router to create and has not seen turned on yet: that one it turns on, in every check until it has seen it on once, also when the answer to the creation or to turning it on was lost. HomeBlaze recognizes it by the PAN ID it requested, remembered before it asked, and then by its extended PAN ID. It forgets it once seen on, when the border router has another network, when the border router URL changes and when HomeBlaze restarts. Any other network stays off, because someone may have turned it off on purpose. |
| The border router cannot be reached or is restarting | Shows why and what to check, and tries again. The Matter server keeps the dataset. |
| The border router's state cannot be read | Shows why. The dataset is still stored in the Matter server, as when the firmware version cannot be read. |

HomeBlaze stores the dataset in its own entry of the Matter server, `homeblaze-thread-` and the extended PAN ID, and never writes the default entry or an entry of another program. It adds devices over Bluetooth with that entry, so a Thread device needs a reachable border router whose dataset is stored, and a Wi-Fi device needs the Wi-Fi credentials. Until the entry is stored, a code that also names the network and a manual code are added on the network only, and a code that names only Bluetooth is refused while the server's default entry holds a dataset. Other programs that add devices through the same server use its default entry. HomeBlaze never removes an entry, so the server keeps the keys of every network the border router had. While the connection uses a border router, a dataset cannot be set by hand. If another program gives the Matter server a Thread network while HomeBlaze creates its first one, the server keeps both.

The page and the widget show whether the border router is connected to its Thread network and whether that network was passed to the Matter server (in place of whether a Thread dataset is set), and the page also shows whether the border router is reachable, the state of the Thread network, its name, the stick's firmware and what to check when something is wrong. HomeBlaze cannot tell wrong firmware from other reasons why the border router does not answer. It never shows, logs or stores the dataset.

#### Effects on the host

The border router needs the host's network and the `NET_ADMIN` capability, so use a host you trust with that.

- **Firewall.** On start, it adds IPv6 rules for its Thread interface `wpan0`: a chain `OT_FORWARD_INGRESS` that filters forwarded traffic into Thread, and a rule in `DOCKER-USER` (or `FORWARD`) that accepts traffic from Thread to the LAN interface. The compose file turns off the IPv4 rules of the image. It also adds four ipsets, `otbr-ingress-*`, which have no effect without the rules; hosts such as Ubuntu have no `ipset` command, so list them with the one of the image: `docker compose --profile thread exec thread ipset list -n`. A normal stop removes the rules and the ipsets. After a forced kill, also the one when a stop takes longer than 30 seconds, they remain until the next normal stop of the service or a host restart. To remove them, start the service and stop it normally. [Remove it](#remove-it) shows how to check that none remain.
- **Network announcements.** It sends IPv6 router advertisements on the LAN, with a route to the Thread network and, when the LAN has no suitable IPv6 prefix of its own, also a local one (ULA) from which every device can take an address. They do not offer it as default gateway, unless another program on the host already announces one, which they then repeat. It announces itself and the Thread devices over mDNS.
- **mDNS.** The image answers mDNS with OpenThread's own responder and contains neither Avahi nor mDNSResponder. It shares UDP port 5353 with an `avahi-daemon` on the host, as on Raspberry Pi OS and Ubuntu, and with the Matter server, because each of them allows other programs to use the port, so none of them needs to be stopped. When Avahi starts after the border router, it logs a warning that another mDNS stack runs on this host and then shares the port as well. Only `disallow-other-stacks=yes` in `/etc/avahi/avahi-daemon.conf` keeps the port to Avahi; leave it at its default `no`, else the border router cannot announce itself and the Thread devices.
- **IPv6 forwarding.** HomeBlaze and the compose file never change it, and the Matter server on the same host does not need it; only other controllers and border routers on the LAN do (`net.ipv6.conf.all.forwarding=1`), which matterjs-server advises against, so turn it on only behind a firewall and check that the host still accepts router advertisements.

#### Remove it

1. Remove each Thread device in HomeBlaze, while the border router still runs.
2. Remove the **Thread border router URL** from the controller.
3. Run `docker compose --profile thread stop thread`, then `docker compose --profile thread rm thread`. A normal stop also removes the firewall rules and the ipsets.
4. Check that the host is clean:
   - `ip link show wpan0` says that the device does not exist.
   - `sudo ip6tables -S | grep -E "OT_|wpan0"` prints nothing.
   - `docker compose --profile thread run --rm --entrypoint ipset thread list -n`, which runs only the `ipset` command of the image, prints no `otbr-ingress-*`. Keep the stick plugged in until this check is done, because the command needs its device.

   If something remains, which happens only after a forced kill, restart the host, or start the service and stop it normally with `docker compose --profile thread up -d thread` and `docker compose --profile thread stop thread`, then check again.
5. Remove `THREAD_RADIO`, and `THREAD_INTERFACE` if set, from `.env`, and `thread` from `COMPOSE_PROFILES`. Undo any change to forwarding.
6. `data/Matter/Thread` holds the keys of the network. Delete the folder only when you no longer need that network. The Matter server keeps HomeBlaze's entries with their keys in `data/Matter/Server`; to start Matter over while you keep the Thread network, delete only `data/Matter/Server`, never all of `data/Matter`.

## Adding Devices

On the Matter page, enter the device's QR code payload (`MT:...`, the text of the QR code) or its 11- or 21-digit manual pairing code in **Add device** and select **Add device**. The panel first shows what the code says: the vendor and product IDs and how the device can be found, which a manual code does not say. Commissioning can take a few minutes, during which the panel shows a progress bar; the server gives up by itself when it finds no device, by default after 3 minutes. **Cancel** only stops waiting: the server has no way to stop commissioning, so the device can still appear. You can start another attempt at once; if it fails while the canceled one still runs, the panel says "The previous commissioning is still running.", because the device and the server stay busy with the first one until it succeeds or the server gives up. A definitive answer, such as an invalid code or a rejected pairing code, keeps its own message. HomeBlaze tracks the canceled attempt only while the connection to the server lasts: the server keeps commissioning after a reconnect, but HomeBlaze no longer knows of it. The new node appears in the list marked **New** and opens.

The controller's **Commission device** operation does the same from the subject browser, and agents can run it with a code you give them.

- A device that is already on your network, such as a device shared from Apple Home, Google Home or Alexa, or a bridge, is found on the network. In the other ecosystem, choose the option that turns on pairing mode or shares the device with another controller, and use the code it shows.
- A new Wi-Fi or Thread device is commissioned over Bluetooth, which needs [Bluetooth](#bluetooth) on the server and the Wi-Fi credentials or the Thread dataset that the server hands to the device. When a QR code names only Bluetooth and the server has no Bluetooth adapter, the panel says so and does not start. When the server has an adapter but neither Wi-Fi credentials nor a Thread dataset, the panel says so, offers to set them and does not start; with either one set, commissioning starts, except with a [Thread border router](#thread-border-router) whose network is not stored yet while the server's default entry holds a dataset.
- A QR code that names neither Bluetooth nor the network, such as one that names only the device's own Wi-Fi access point, which the server does not use, is searched on the network only.
- A manual code does not say how the device can be found, so the server tries Bluetooth when it has an adapter.

The panel and the operation report a failure in plain words, such as "The pairing code is not valid.", "No device found. Is it in pairing mode and on the same network?" or "The device rejected the pairing code."; the log holds the server's technical error.

### Wi-Fi and Thread credentials

A Wi-Fi or Thread device added over Bluetooth gets the network to join from the Matter server: a Wi-Fi device the Wi-Fi network name (SSID) and password, a Thread device the Thread network's active operational dataset. Set them in the **Wi-Fi and Thread** section of the Matter page before you add such a device. The dataset is the hex text a Thread border router exports, for example `ot-ctl dataset active -x` on an OpenThread Border Router; spaces and line breaks are removed. The password and the dataset are hidden as you type them. The values go to the server, which stores them; HomeBlaze stores neither, and the page header shows only whether each is set. With a [Thread border router](#thread-border-router), HomeBlaze stores the border router's dataset in its own entry and the field is not shown.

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

1. Stop HomeBlaze, the Matter server and, if it runs, the Thread border router on the old host: `docker compose --profile matter --profile thread stop`.
2. Copy the whole compose folder, with the compose file, `.env` and `data`, to the new host as root, for example with `sudo rsync -a` or on a USB disk.
3. With a Thread border router, move the Thread stick to the new host as well, and set `THREAD_RADIO` in `.env` for that host, and `THREAD_INTERFACE` if you set it (see [Start the border router](#start-the-border-router)).
4. On the new host, which must be on the same network as the devices (see [Matter server](#matter-server)), update `COMPOSE_DIR` in `.env` if the folder's path changed, then start with `docker compose --profile matter --profile thread up -d` (without `--profile thread` when there is no border router), or with `docker compose up -d` when `COMPOSE_PROFILES` lists the profiles.

`data/Matter/Thread` holds the Thread network's keys and `data/Matter/Server` the dataset HomeBlaze passed on, so with both folders the border router on the new host runs the same Thread network and the Thread devices rejoin it without being added again. Move both folders together: a new host with only `data/Matter/Server` has a border router without a network, and HomeBlaze then refuses to create one while the Matter server knows the old one (see [Troubleshooting](#troubleshooting)). Place the stick within reach of the Thread devices: they extend each other's range, but at least one of them has to reach the stick.

Never run the old and the new host at the same time with the same `data/Matter/Server`: both would open sessions to the devices as the same controller, so each disturbs the subscriptions and commands of the other. Once the new host runs, delete the old copy. With only a few devices, setting up the new host from scratch and [adding the devices again](#adding-a-device-again) is simpler, and the new fabric leaves nothing of the old one behind.

## Removing the Matter integration

1. While the server is connected, remove each device with **Remove** on the Matter page or its node's Delete button. A device that cannot be reached stays on the fabric; reset it to factory settings before adding it elsewhere.
2. Delete the Matter controller.
3. With a Thread border router, remove it with steps 3 to 5 of [Remove it](#remove-it), which also check that the host is clean.
4. Run `docker compose --profile matter rm -sf matter-server matter-server-init`, and remove `matter` from `COMPOSE_PROFILES` in `.env` if it is listed there.
5. When you no longer need it, delete the server's data, and the Thread network's keys in `data/Matter/Thread`, with `sudo rm -rf data/Matter`. **This cannot be undone**: without the [fabric's keys](#matter-server), every device has to be reset and added again.

## Troubleshooting

- **"The socket ... does not exist. Start the Matter server (compose profile "matter")."**: the server is not running. Start the profile with `docker compose --profile matter up -d` and check `docker compose --profile matter logs matter-server`. When that log is empty, the init service failed and kept the server from starting: check `docker compose --profile matter logs matter-server-init`.
- **Bluetooth does not work**, the controller shows **Bluetooth: off**, or the server log shows `write EPIPE`: check that the whole [Bluetooth](#bluetooth) block is uncommented, including `security_opt`, that the host has an adapter (`bluetoothctl list`) that is powered on and not blocked (`bluetoothctl power on`, `sudo rfkill unblock bluetooth`), and that BlueZ runs (`systemctl status bluetooth`).
- **"The Matter server has schema version ..."**: the server is older than matterjs-server 1.5.0 (schema version 14); update the image.
- **"No device found. Is it in pairing mode and on the same network?"**, or **"No device found. Is it in pairing mode, and on the same network or close to the Matter server's Bluetooth adapter?"** after a search that also used Bluetooth: a device closes its pairing mode after some minutes, and many open it again when powered off and on, such as by taking the battery out and putting it back. Otherwise IPv6 or mDNS does not reach the device, so check that the server runs with [host networking](#matter-server) on the same network, or move the device closer to the Bluetooth adapter.
- **"The Thread border router cannot be reached"**: see `docker compose --profile thread logs thread`. Docker reporting the missing device `/dev/homeblaze-thread-needs-THREAD_RADIO` means that `THREAD_RADIO` is not set.
- **The `thread` service restarts again and again**: `docker compose --profile thread logs thread` says why. "ip6tables does not work on this host" is a problem of the host: it needs IPv6 and nf_tables support in its kernel, and the service needs the `NET_ADMIN` capability of the compose file. "The IPv4 firewall workaround of the compose file does not fit this border router image" means that the image changed, see [No IPv4 firewall rules](#no-ipv4-firewall-rules). "The web interface workaround of the compose file does not fit this border router image" also means that the image changed: return the image of the `thread` service to the version that the compose file of your HomeBlaze release pins.
- **"The border router has no Thread network, but the Matter server has the dataset of one"**: `data/Matter/Thread` was lost, or the Matter server has the network of another program. Stop the `thread` service, restore `data/Matter/Thread` from a backup and start it again. The old network's entry stays on the Matter server, so HomeBlaze never creates a network by itself there again. To start a new network, create one by hand with the commands for a name of your own in [Start the border router](#start-the-border-router). HomeBlaze then adds an entry for it; devices of the old network have to be reset and added again.
- **"The Thread network of the border router has not been passed to the Matter server yet"**: while the Matter server's default entry holds a dataset, a device whose code names only Bluetooth is refused until HomeBlaze's entry is stored, also a Wi-Fi device. Wait until the Matter page shows the Thread network as passed to the Matter server.
- **A bridged device shows no values**: the bridge reports it unreachable; check the device in the bridge's own app.

## Subjects

```
Matter controller                         /Devices/Matter
 └─ Nodes[nodeId]                         MatterNode: one commissioned device or bridge
     ├─ Clusters[clusterId]               raw clusters of endpoint 0 (Basic Information, ...)
     ├─ Battery, Meter                    battery and meter of endpoint 0, if it has them
     └─ Devices[endpoint]                 MatterDevice or a device class
         ├─ Clusters[clusterId]           raw clusters of the endpoint
         ├─ Battery                       MatterBattery, if the endpoint has a battery
         ├─ Meter                         MatterPowerMeter or MatterPowerSensor, if the endpoint measures power
         └─ Parts[endpoint]               child endpoints, such as the sensors of a multi-sensor
```

A node shows the manufacturer, model, product code, serial number, hardware revision (`HardwareRevision`) and software version (`SoftwareVersion`) of the device and whether it is connected. A Thread node also shows its signal strength (`SignalStrength`) in dBm: for a minimal or sleepy end device the link to its parent, for a router or a full end device the strongest link to a neighbor router, using the average the device measured, else the last value. It updates whenever the device reports its neighbor table, and is empty when the table lists no such link, while it is not reported and for Wi-Fi and Ethernet nodes. A bridge such as the Hue Bridge is one node whose devices are the bridged devices. Keys are Matter IDs, so paths stay stable: `/Devices/Matter/Nodes[1]/Devices[3]` is endpoint 3 of node 1.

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
| `MatterThermostat` | Thermostat | `IThermostat` (see [Thermostat](#thermostat)) |
| `MatterButton` | Generic Switch with momentary buttons | `IButtonDevice`, events of type `ButtonEvent` |
| `MatterDevice` | every other device type | `IDeviceInfo`, `ISoftwareState`, `IConnectionState` and the raw clusters |

Every device shows its identity (`IDeviceInfo`) and software version (`ISoftwareState`, without updates): a bridged device and each of its parts show the identity and version the bridge reports for that bridged device, every other device shows the node's. A device has an **Identify** operation when it can identify itself, for example by blinking. A light offers what its device type can do; when it lacks a cluster or feature its type allows, such as color temperature on an extended color light, it shows no value for it, and the matching operation reports that it is not supported. While a device is not connected, its operations report "The device is not connected." instead. Brightness, color temperature and humidity are fractions from 0 to 1 (shown as percent), temperatures are in °C and illuminance in lux. A device title is the name the bridge reports for the device. Without one, a bridged device takes the product name the bridge reports for it, a part of a bridged device the name of that bridged device, and every other device the name set on the node, else the node's product name. A bridged device without any name of its own takes the bridge's name with its endpoint number ("Living Room Bridge 3"), never the bare bridge name. When devices of one node, or parts of one device, would get the same title from such a fallback, each gets its endpoint number, such as the outlets of a power strip ("Power Strip 1", "Power Strip 2").

### Conversions

| Value | Matter attribute | Conversion |
|---|---|---|
| Temperature (°C) | Temperature Measurement MeasuredValue | as is, converted by the cluster (see below) |
| Humidity (0 to 1) | Relative Humidity Measurement MeasuredValue | as is, converted by the cluster |
| Illuminance (lux) | Illuminance Measurement MeasuredValue | as is, converted by the cluster |
| Presence | Occupancy Sensing Occupancy | the Occupied bit |
| Door state | Boolean State StateValue | `true` (in contact) is `Closed`, `false` is `Open` |
| On | On/Off OnOff | as is; turning on and off sends On and Off |
| Brightness (0 to 1) | Level Control CurrentLevel (1 to 254) | value / 254, also while the light is off, when it is the level the light turns on at (see [Brightness while a light is off](#brightness-while-a-light-is-off)); setting 0 sends Off, any other value MoveToLevelWithOnOff with the level clamped to MinLevel and MaxLevel (a MinLevel or MaxLevel of 0 counts as 1, and a MinLevel above MaxLevel gives MaxLevel) |
| Color temperature (0 warm to 1 cool) | Color Control ColorTemperatureMireds | (max - value) / (max - min) over ColorTempPhysicalMinMireds and ColorTempPhysicalMaxMireds, clamped; empty unless the light is in color temperature mode. Setting it sends MoveToColorTemperature with ExecuteIfOff in OptionsMask and OptionsOverride, so it also applies while the light is off |
| Battery level (0 to 1) | Power Source BatPercentRemaining | as is, converted by the cluster |
| Battery low | Power Source BatChargeLevel, else BatPercentRemaining | BatChargeLevel other than `Ok`; without it, a level of at most 0.1 |
| Power (W) | Electrical Power Measurement ActivePower | as is, converted by the cluster; positive when the measured endpoints import power |
| Imported and exported energy (Wh) | Electrical Energy Measurement CumulativeEnergyImported and CumulativeEnergyExported | the Energy field (mWh) / 1000 |
| Voltage (V) | Electrical Power Measurement RmsVoltage, else Voltage | as is, converted by the cluster |
| Current (A) | Electrical Power Measurement RmsCurrent, else ActiveCurrent | as is, converted by the cluster |
| Frequency (Hz) | Electrical Power Measurement Frequency | as is, converted by the cluster |
| Color (`#RRGGBB`) | Color Control, by color mode | Hue and saturation mode: CurrentHue × 360 / 254 (EnhancedCurrentHue × 360 / 65536 in enhanced mode) and CurrentSaturation / 254, as HSV with full value. XY mode: CurrentX and CurrentY / 65536 as CIE xy with Y = 1, through sRGB (D65) scaled to the largest channel. Empty in color temperature mode. Setting it sends MoveToColor when the light has the XY feature, else MoveToHueAndSaturation when it has the hue and saturation feature, both with ExecuteIfOff in OptionsMask and OptionsOverride, so it also applies while the light is off. Brightness stays with Level Control |

Cluster attributes and command fields whose unit the specification defines are in HomeBlaze units on the cluster subject itself, and the property panel shows the unit of a state attribute, such as `Clusters[1026]/MeasuredValue` of a temperature sensor, 21.5 °C for the 2150 the device reports. Writing such an attribute with its `Set...Async` method, and the parameters of commands for such fields, take the HomeBlaze unit as well. A value outside the range of the wire type, or between two of its steps, such as 21.555 °C for a setpoint in steps of 0.01 °C, is refused before anything is sent. A factor of 1 only adds the unit and keeps the integer type. Struct fields, event data and the payload classes that the command overloads take keep the units of the specification.

| Matter unit | HomeBlaze unit | Conversion |
|---|---|---|
| `temperature` and Thermostat `TemperatureDifference` (0.01 °C), the tolerance of Temperature Measurement, the constant temperatures of a pump | °C | value / 100 |
| Thermostat `SignedTemperature` and `UnsignedTemperature` (0.1 °C), the amount of SetpointRaiseLower | °C | value / 10 |
| `percent`, the PI demands of a thermostat | percent (0 to 1) | value / 100 |
| `percent100ths`, relative humidity (0.01 %) | percent | value / 10000 |
| Power Source BatPercentRemaining (0.5 %) | percent | value / 200 |
| Pump Configuration and Control Capacity (0.005 %) | percent | value / 20000 |
| Electrical Power Measurement PowerFactor (0.01 %) | a ratio without unit | value / 10000 |
| mA, mV, mW, mVA, mVAR, mWh, mAh, mHz | A, V, W, VA, var, Wh, Ah, Hz | value / 1000 |
| Flow (0.1 m³/h) | l/h | value × 100 |
| Pressure (0.1 kPa) | hPa | unit only |
| Hz, W, hours and kWh of Power Source, Pump Configuration and Control and Microwave Oven Control | Hz, W, h, kWh | unit only |
| Illuminance (10,000 × log10(lux) + 1) | lux | 10^((value - 1) / 10000), rounded to 0.01 lux; 0, too low to measure, gives 0 |
| Concentrations, mireds, levels, tenths of a second, money and other values | none | as specified |

### Battery and meter

A battery and an electricity meter can belong to any device type, so they are child subjects of the node or device whose endpoint has their clusters, not part of the device classes:

- `Battery` is a `MatterBattery` (`IBatteryState`) for a Power Source cluster whose features include a battery; a wired power source has none. A battery on endpoint 0 belongs to the node; one on another endpoint to the device or part of that endpoint, such as the contact sensor of a door sensor or a bridged device.
- `Meter` is there for an endpoint with an Electrical Power Measurement or an Electrical Energy Measurement cluster, on the node for endpoint 0 as with the battery. With only one of the clusters, the values of the other are empty, and an energy cluster that reports only periodic energy, without the cumulative energy, gives no energy either. It reports voltage, current and frequency (`IElectricalVoltageSensor`, `IElectricalCurrentSensor`, `IElectricalFrequencySensor`). The Power Topology cluster of the endpoint names the endpoints it measures: every endpoint of the node, the endpoint and the endpoints below it, or a list of endpoints; without it, the endpoint itself. When one of them has a device type that consumes power itself, such as a light, an appliance or a device type HomeBlaze does not know, the meter is a `MatterPowerSensor` (`IPowerSensor`), which reports that consumption. Otherwise, as for a plug, a mounted load control, an electrical sensor or a power source, it is a `MatterPowerMeter` (`IPowerMeter`), which reports the power flowing through it and the imported and exported energy.

While the device is not connected, their values are empty and they stay. A child is replaced when its clusters or the kind of meter change. Endpoints that are not devices, such as the aggregator of a bridge, have no battery or meter.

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

#### Thermostat

A `MatterThermostat` maps its Thermostat cluster, whose temperatures the cluster already converts to °C:

| Value | Thermostat attribute | Conversion |
|---|---|---|
| Temperature (°C) | LocalTemperature, else MeasuredValue of a Temperature Measurement cluster on the endpoint, such as for a thermostat with the LocalTemperatureNotExposed feature | as is |
| Heating setpoint (°C) | OccupiedHeatingSetpoint, or UnoccupiedHeatingSetpoint while a thermostat with the Occupancy feature reports that nobody is present | as is; empty without the Heating feature, and then its operation is disabled. Setting it writes the same attribute |
| Cooling setpoint (°C) | OccupiedCoolingSetpoint or UnoccupiedCoolingSetpoint, chosen the same way | as is; empty without the Cooling feature, and then its operation is disabled. Setting it writes the same attribute |
| Thermostat mode | SystemMode | Off is `Off`; Heat and EmergencyHeat are `Heat`; Cool and Precooling are `Cool`; Auto is `HeatCool`; FanOnly, Dry, Sleep and any other mode are `Other`. Setting `Off` writes Off; `Heat`, `Cool` and `HeatCool` write Heat, Cool and Auto and need the Heating, Cooling or AutoMode feature |
| Running state | ThermostatRunningState | `Heating` when a heat stage runs, else `Cooling` when a cool stage runs, else `Fan` when a fan stage runs, else `Idle` |

A setpoint is refused before anything is sent, also while the thermostat is not connected, only when it is outside the range of the wire type or between two of its steps of 0.01 °C. The thermostat checks its own limits and the deadband between the setpoints in auto mode, and a setpoint or mode it rejects fails with the error it reports. Setting a setpoint or mode the thermostat cannot have, such as a cooling setpoint without the Cooling feature, reports that it is not supported, and `Other` cannot be set. `HeatCool` is Matter's Auto, in which the thermostat heats below the heating setpoint and cools above the cooling setpoint, and Home Assistant's heat_cool; it does not follow a schedule. The limits, presets and schedules are in the raw Thermostat cluster, the fan in the raw Fan Control cluster.

### Availability

A node is connected while the server reaches it, and a bridged device while its bridge reports it reachable. While a node or device is not connected, its readings are empty, so automations treat them as unknown; its name and identity stay. The values return as soon as the device reports again. When a bridged device is reachable again, HomeBlaze reads its node again, as the server does not send its unchanged values; a read that fails with an error that can pass, a server error or a timeout, is retried, waiting from 1 second up to 1 minute, until it succeeds, the node is gone or the connection ends. A report of the device while a read runs adds one more read after it. When HomeBlaze loses the connection to the server, every reading is empty until it has connected again, which it tries every `RetryInterval`. When HomeBlaze shuts down, the readings keep their last values and only the controller, nodes and devices report disconnected, as with the other integrations, so the history gets no empty value at each shutdown. A command or operation that waits while the connection ends fails with "The connection to the Matter server was closed." after a saved change of `ServerUrl` or `ThreadBorderRouterUrl` or shutdown, or "The connection to the Matter server was lost." otherwise.

### Matter attributes

Every attribute of every supported cluster is a property of the cluster subject under `Clusters`, in the units of the Matter specification or, where the specification defines a unit, in HomeBlaze units (see [Conversions](#conversions)), with times as date and time and durations as time spans (such as the hold time of an occupancy sensor), for example `/Devices/Matter/Nodes[1]/Devices[3]/Clusters[6]/OnOff` (cluster 6 is On/Off). These properties are readable by path in pages and automations.

Most attributes are state: the property panel lists them with their units, agents see them, and the history records them. A bool, an enum or a bitmap is a discrete value. These attributes are not state:

- byte strings and lists of them, such as keys, certificates, addresses and network IDs
- the clusters of security and commissioning (access control, commissioning, credentials, keys, groups, bindings, the network and Thread and Wi-Fi management, TLS, firmware update providers), of diagnostics and time (general, software, Thread, Wi-Fi and Ethernet diagnostics, diagnostic logs, time synchronization), the Descriptor, whose structure the subject tree shows, and the clusters of streaming sessions; of these, the reboot count, the active hardware, radio and network faults, the Thread routing role and the commissioning window status are state
- the identity that the node and its devices show: vendor, product, part number, serial number, hardware and software version, name and, of a bridged device, whether it is reachable
- the values that the battery and the meter show: the battery level and charge level of Power Source, the RMS voltage and current, active power and frequency of Electrical Power Measurement, and the cumulative energy of Electrical Energy Measurement
- the lift and tilt percentages of a window covering, less precise copies of the state values in hundredths of a percent
- the five attributes every cluster has (FeatureMap, ClusterRevision, the attribute list and the accepted and generated command lists)

History records numbers, bools, texts, enums and bitmaps. Times, durations, structs and lists are state that the property panel shows, but history does not record them. It does not record nine secondary values of a power meter either (voltage, active, reactive, apparent and neutral current, reactive, apparent and RMS power, and the power factor), which change every few seconds; the meter records voltage and active current where the device reports no RMS values. Nor does it record the time that remains of a level or color transition or of a timed on or off. The reboot count of a node, door events of a door lock, actuations of a window covering and the lifetime hours and energy of a pump are cumulative counters. A value that a device class maps as well, such as the temperature of a temperature sensor, is recorded at both paths. While a device is not connected, its attributes are empty, so each value records an empty entry and the returning value.

The Matter page lists every attribute, state or not: select a node, then a cluster of the node or of one of its devices, and its values show as they change. Numbers show in the units of their property, such as 21.5 for a temperature in °C. A time shows as date and time in your time zone, as elsewhere in HomeBlaze, and a local time of the device, such as the local time of the Time Synchronization cluster, as the device has it, without a time zone. A duration shows with its units, such as `5m` or `1h30m`, as the operation dialog accepts it, an enum its name with its number, such as `Toggle (2)`, and the lists of attribute, command, event and cluster IDs and the vendor and product IDs show in hex, such as `[0x0000, 0x4001]` or `0xFFF1`. Lists show their items and structs their fields with the names the server uses, such as `[{deviceType: 256, revision: 1}]`. A struct field shows as the server sends it: a time as a number since 2000-01-01, in seconds or, for a microsecond field, in microseconds, a duration in seconds, and a field the device leaves out not at all. Clusters that a manufacturer defines itself are not shown.

The commands of a cluster are operations of the cluster subject, so even a device without a HomeBlaze class can be controlled: open the cluster in the subject browser and run, for example, `Toggle` on cluster 6. Numbers are entered as plain numbers, in the HomeBlaze unit the parameter shows where the specification defines one and in the cluster's units otherwise, times as date and time and durations with a unit, such as `60s`, `5m` or `1h30m`, or as `00:05:00`; a duration without a unit is refused. An optional field left empty is not sent, so the device uses its default, such as the default open duration of a valve. Commands that answer with a response, such as Start of an operational state, a mode change or launching an app or URL, are not offered as operations at all; code can call their methods. Commands that administer the device, the fabric, access, keys, certificates, PINs or the network (commissioning, network, firmware updates, door lock users and codes, parental control PINs, camera streams) are not offered as operations. Commands that unlock, open, disable a safety or parental protection or start something hazardous ask for confirmation and cannot be run by agents: unlocking a door lock, moving a closure (a door, gate, garage door or window), opening a valve, suppressing, disabling or resetting an alarm, saving or removing a camera preset, loosening parental controls, starting a microwave oven, charging an electric vehicle or running an action a bridge defines.

### Events

A `MatterButton` publishes a `ButtonEvent` for each press (`Down`), long press (`Repeat`), release (`Release`) and long release (`LongRelease`), which automations can trigger on. Every other Matter event is published by its cluster subject as its own event type, such as `SwitchMultiPressCompleteEvent` with the number of presses, or `BooleanStateStateChangeEvent`. An event carries the time the device reports when that is a date and time; when the device reports the time since it started, or no time, the event carries the time it was received. An event whose number is not newer than the last event of its node, such as one the server delivers again after it restarted, is dropped. The numbering starts anew when a node is commissioned again under the same node ID, or when the device behind a node ID changes (its UniqueID, else its vendor ID, product ID and serial number), such as after the server's storage was reset while HomeBlaze was not connected. An observer that throws is logged with its type and stays subscribed; the connection, the other observers and later events are not affected, so every observer gets every event. When a device or cluster is removed or replaced, or its node is removed, its events complete; they do not complete when HomeBlaze shuts down.

## Limitations

- Device classes exist only for the device types listed under [Subjects](#subjects). Door locks, window coverings and room air conditioners are controlled through their raw clusters.
- A thermostat offers cooling whenever it has the Cooling feature, also when its ControlSequenceOfOperation says that the installation only heats; the thermostat then rejects it.
- Clusters that a manufacturer defines (issue #1061), group commands, firmware updates, Intermittently Connected Devices management and camera streaming (stream management, push transport and WebRTC) are not supported, and there is no QR code scanning with the camera. Camera settings (pan, tilt, zoom and presets) and zone management are offered as operations; saving or removing a preset and removing a zone or trigger require confirmation.

## Security

matterjs-server has no authentication: whoever reaches its socket or port controls every device of the fabric. The compose profile therefore opens no port. If you run the server with a `ws://` URL, keep that port on a trusted network. Wi-Fi passwords and Thread datasets are stored by the server, never by HomeBlaze. The mode 700 of `data/Matter/Server` keeps other local users out, but a host user with uid 1000 can read the fabric's keys and use the socket.

The REST API of the Thread border router has no authentication either, returns the keys of the Thread network and can change or delete the network, so access to it is access to the network. It also allows requests from every website (`Access-Control-Allow-Origin: *`), so even when it listens only on `127.0.0.1`, a website opened in a browser on that host may be able to read the keys. The compose file therefore lets it listen only on a Unix socket in `data/Matter/Thread`, which only root can open, and turns off the border router's web interface, which has no login. The HomeBlaze container runs as root and sees that folder; the Matter server does not. Whoever can read a backup of `data/Matter` has the keys too, also those of earlier networks in the Matter server's entries. Use an `http://` URL only for a border router on a network you trust completely: the keys are sent unencrypted. Creating a network needs OpenThread Border Router v2026.09.0 or newer, because older versions ignore the condition that protects an existing network. With them, the protection against overwriting a network is not guaranteed, and HomeBlaze does not check the version.

## Design Decisions

### Generated subjects instead of a connector

Matter's data model is standardized, so subjects generated from it cover every cluster, and the device classes map them to the HomeBlaze interfaces. A connector that maps attributes to properties of any subject, like the Modbus connector, pays off when users model their own subjects; here its only user would be the generated code.

### Raw attributes are state by rule

The device classes expose the HomeBlaze interfaces as `[Derived]` `[State]` properties in HomeBlaze units, computed from the generated cluster subjects. The generated cluster subjects hold every Matter attribute as a tracked property, and most of them are state by rule: a type rule, a list of excluded clusters with included exceptions and a short list of excluded attributes in the generator decide it (see [Matter attributes](#matter-attributes)).

- Alternatives: (A) raw properties with `[State]` as well as the device values, which records a value that a class maps twice, under the raw path and the device path; (B) only raw cluster subjects, with the HomeBlaze interfaces on the cluster subjects, which spreads one device over several subjects and makes a device appear once per cluster; (C) device classes only, with raw properties without `[State]`, which hides every value no class maps from the property panel, agents and history. A is chosen, as values without a class, such as the readings of a pump or the setpoint limits of a thermostat, are otherwise visible nowhere. It closes issue #1060.
- Duplicates: `[State]` is fixed per generated property, but whether a class maps an attribute depends on the endpoint: excluding the temperature of Temperature Measurement would hide a refrigerator cabinet's temperature. So only attributes that a class maps on every endpoint that has them are excluded: the identity of the node and of bridged devices, and the values of the battery and the meter (see [Capabilities as child subjects](#capabilities-as-child-subjects)). Values that device classes map, such as on and off, levels, colors and measurements, are recorded twice; they change rarely.
- Not state: byte strings hold keys, certificates and IDs; security and commissioning are administration, as in the denied operations; diagnostic counters change without being reported, so their values are stale between reads; the endpoint tree already shows the Descriptor.
- Derived rather than set: the interceptor recalculates a derived property when any property its getter read changes, also on another subject and also when the `Clusters` dictionary is replaced. Applying a raw value is therefore the only write, and clearing raw values while a device is unavailable empties the device values without further code. A device that set its own properties from each cluster update would need a second write path that must be kept in step.

### Capabilities as child subjects

The battery and the meter are child subjects (`Battery` and `Meter`) of the node or device of their clusters' endpoint, as the Z-Wave battery and meters are, and derive their values from those clusters.

- Alternatives: the interfaces on each device class, which would need a class for every combination of device type, battery and meter kind, as interfaces are static, and would show empty battery values on a mains-powered sensor; the interfaces on the cluster subjects, which would title the values by cluster and make a device appear once per cluster.
- Placement: on the cluster's own endpoint, so every battery appears exactly once, also on a bridged device or a part. A Power Source EndpointList is not used: revision 1 clusters, such as the one of an Eve door sensor, do not report it.
- Battery: by the Battery feature in the FeatureMap of Power Source, read from the node's data like the momentary switch rule, so the battery stays while the device is not connected and appears once a FeatureMap that arrives later has the feature.
- Meter kind: Power Topology only names the measured endpoints, and a plug and a light report the same topology, so the device types of those endpoints decide. The types that do not consume power themselves are defined by role (load controls, metering and utility, sources that can feed power in, infrastructure), and every other type consumes, also one HomeBlaze does not know. A test fails when a new data model brings a type that is in neither the list of the code nor the test's list of consuming types, so each new type gets a deliberate choice.
- Exclusions: as the children show their values on every endpoint that has the clusters, the raw values are not state, so history records them once. The meter shows the RMS voltage and current where the device reports them, else Voltage and ActiveCurrent. These two stay state but are not recorded, since beside the RMS values they can differ from them: ActiveCurrent is the in-phase current, smaller than the RMS current at a power factor below 1, and negative on export.

### One light class per Matter light device type

Each Matter light device type (On/Off, Dimmable, Color Temperature and Extended Color Light) has its own class, each adding to the one before it.

- Why: a light offers only the values and operations its type can have, so an on/off light shows no brightness and no brightness operation; one class with every light interface would show empty values and operations that always fail on most lights.

### Thermostat abstraction

`IThermostat` has a heating and a cooling setpoint, a mode and a running state, and inherits the temperature from `ITemperatureSensor`. `MatterThermostat` shows the setpoints in effect, so they follow the Occupancy of the thermostat, and writes the same one.

- Two setpoints: one target temperature cannot express heat-cool mode, in which the thermostat heats below one setpoint and cools above the other.
- `HeatCool` rather than `Auto`: many thermostats use auto for following a schedule. Matter's Auto is `HeatCool` and Home Assistant's heat_cool.
- One class: a setpoint the thermostat cannot have stays empty and its operation is disabled, so one class covers every combination of features. A mode it cannot have reports that it is not supported, as the operation dialog cannot leave out single values of an enum.
- `Other` stays a mode: an empty mode would read as unknown while the thermostat runs fan only, dry or sleep; the raw SystemMode tells which.
- No limit check in HomeBlaze: the thermostat knows its limits and deadband and rejects what it cannot take. Limits, presets, schedules and the fan stay in the raw cluster until a consumer needs them.
- The raw Thermostat values stay state and are recorded at both paths: a room air conditioner has the Thermostat cluster too but no class that maps it, and only one of the occupied and unoccupied setpoints is in effect.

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

Leaving the page stops the wait as Cancel does. The commissioned node is found by the node ID that commissioning returns, so it is marked and opened when its `node_added` event arrives, before or after the answer. The controller keeps tracking a canceled request until the server answers it or the connection ends, also after leaving the page, so a new attempt starts at once and one that fails meanwhile names the running commissioning as the likely cause; a definitive answer of the code or the device keeps its own message. Only canceled requests count: an attempt that another caller, such as a second browser tab or an agent, still waits for reports its own failures to that caller.

- Alternatives: no Cancel, which leaves the panel waiting for up to 3 minutes; hiding the node that appears after a cancel, which would hide a device the fabric now holds; blocking new attempts until the canceled one ends, which holds back a new code for a different device for up to 3 minutes.

### The border router's dataset wins, in an entry of its own

The border router is checked only while the Matter connection lasts: its checks start with the connection, use the border router URL that was saved last when the connection was made, and end with it. The controller keeps a copy of both saved URLs and connects, also after a lost connection, only with them, so a URL written without saving is never paired with the other one. A save that changes the server URL or the border router URL connects again, so a border router is never checked against a server of another configuration; a save that changes neither keeps the connection and its checks. Whether a dataset can be set by hand and which entry commissioning names also follow the URL of the connection, not a URL that was changed without saving. HomeBlaze stores the border router's dataset in its own entry, once per connection and when its hash changes, and keeps only the hash. While the connection uses a border router, a dataset set by hand is rejected.

- Why an entry of its own: the default entry can hold the only copy of the keys of another program's network, so a mistake can at worst add a network, never replace one.
- Alternatives: the default entry, which commissioning uses without naming one but which replaces another network; checks that keep running while the server is disconnected, which can show a state that nothing uses and need their own pairing with each connection; reading the URLs when they are needed, which can pair a border router with the wrong server; removing old entries, which can delete keys that devices still use.

### A network is created only where none is known

HomeBlaze creates a network only when neither the border router nor the Matter server has one, and asks the server directly before. The border router writes only if it has no network (`If-None-Match: *`), so of two controllers one creates the network and the other uses it. HomeBlaze turns on only a network that it created: it remembers the requested PAN ID in memory before it asks the border router, takes the first network with that PAN ID as its own, and turns it on in later checks, also of later connections, until it has seen it on once. So a lost answer or an interrupted check still leads to a network that is on, while another network, also one on another border router after the URL changed, stays off.

- Alternatives: creating one also when the server has a dataset, as Home Assistant can, which here would leave your devices behind, because the Matter server never returns its dataset; turning on every network, which overrides someone who turned Thread off on purpose; remembering the created network on disk, which would turn it on again after someone turned it off while HomeBlaze was stopped.

### The REST API listens on a Unix socket

The border router's REST API listens only on a socket in `data/Matter/Thread`, which only root can open, as the Matter server's WebSocket does in `data/Matter/Server`.

- Alternatives: `127.0.0.1`, which the HomeBlaze container cannot reach and which a website in a browser on the host may read; the gateway address of a Docker network, which needs a free subnet and which other containers may reach; a published port, which gives the LAN the keys.

### No IPv4 firewall rules

The compose file replaces the image's `iptables` command with `/bin/false` before it starts, so the image adds no IPv4 rules to the host, and keeps `ip6tables`, which its Thread filter needs. The image's scripts call `iptables` by that name only and go on when it fails. At each start, the service checks that `iptables` fails, that `ip6tables` works, and that the image's `otbr-agent` scripts call no other IPv4 command, such as `iptables-nft` or `iptables-legacy`, do not turn on `set -e` or `errexit` (also as a flag of their first line), and keep the Thread filter in `ip6tables`: an image that uses the nftables backend (`/usr/share/otbr/nftables-backend` holds `1`, or `OTBR_NFTABLES=1`) drops that filter, so it is refused too. When a check fails, the service exits with a log line that says why, and Docker restarts it again and again with a growing delay, repeating the line; see `docker compose --profile thread logs thread`. If the line says the image does not fit the workaround, return the image of the `thread` service to the version that the compose file of your HomeBlaze release pins, or stop the service with `docker compose --profile thread stop thread` until the docs are updated. The image's rules accept all forwarded IPv4 traffic to and from the LAN interface. Docker 29 drops traffic from the LAN to its protected bridge networks before these rules, but the rules get past the deny policy of forwarded traffic for every other interface, such as VPNs, virtual machines and further network cards. They exist for IPv4 access of Thread devices (NAT64), which Matter does not need and which does not work without them. The image version is pinned, and replacing it needs the same check again.

- Alternatives: `OTBR_NFTABLES=1`, which still adds both rules and loses the Thread filter; macvlan, which keeps everything off the host but needs free LAN addresses and the Matter server on that network, and could not be tested.

### The border router runs only with compose

The Aspire AppHost does not start a border router. It would need a stick, change the host's firewall and announce routes on the LAN each time the AppHost starts, also on a developer's computer. For development, set the controller's URL to any border router you already run.

- Alternatives: an AppHost option as for the Matter server, which needs no stick and changes neither firewall nor routes.

### HomeBlaze does not flash sticks

Flash the stick with the web flasher or the command line.

- Why: flashing needs the stick and control over the border router's container, close to control over the host, which HomeBlaze, reachable over MCP and without a login, should not have.
- Alternatives: an operation that stops the border router and flashes the stick; a separate flashing service, which still needs the stick and a way to be started from HomeBlaze.

## Development

The Aspire AppHost has no Thread border router, see [Design Decisions](#the-border-router-runs-only-with-compose). It starts matterjs-server when `AppHost:Matter` is `true` (for example `dotnet run --project src/HomeBlaze/HomeBlaze.AppHost -- --AppHost:Matter=true`). It uses host networking, which Docker supports on Linux only, and listens on `127.0.0.1:5580`; set the controller's `ServerUrl` to `ws://localhost:5580/ws`.

The integration is built on three libraries, each documented in its README: [Namotion.Matter](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Matter/README.md), the client of matterjs-server with the generated cluster types, [Namotion.Matter.Generator](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Matter.Generator/README.md), which generates those types from the matter.js model, and [Namotion.Devices.Matter.Generator](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Devices.Matter.Generator/README.md), which generates the cluster subjects and decides which commands become operations.
