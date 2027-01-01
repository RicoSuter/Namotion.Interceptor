---
title: UniFi
icon: Router
---

# UniFi

Connects to a UniFi OS console over the official, documented UniFi Network API with an API key, without a cloud account or Site Manager. A read-only key is recommended, see [Creating an API Key](#creating-an-api-key). One `UniFiConsole` reads one site of the console: its adopted devices (gateway, switches and access points) with their ports and radios, every client with presence, the networks (VLANs) and the Wi-Fi networks. Clients are linked to the devices and networks they use, so the subject browser shows what is connected where. A few values the official API lacks, such as device temperatures, come from the undocumented internal API, see [Values from the Internal API](#values-from-the-internal-api). Everything is read only: HomeBlaze sends only GET requests, and the client refuses any other request before it is sent.

## Supported Devices

- UniFi OS consoles (Cloud Gateway, Dream Machine and others) that run the UniFi Network application 10.1.84 or later, which introduced the official API.
- Verified on a UCG Fiber with Network 11.1.61 (UniFi OS 6.0.19).
- Not supported: a Network application that does not run on a UniFi OS console, access through Site Manager (`api.ui.com`), EdgeRouter, and UniFi Protect, Access and Talk.

## Setup

1. Create an API key, preferably a read-only one, as described in [Creating an API Key](#creating-an-api-key), and check it as described in [Checking the Key](#checking-the-key).
2. In HomeBlaze, create a **UniFi Console**. The setup searches the network for consoles, see [Discovery](#discovery); select the one found or enter its address by hand. The address field accepts an IPv4 address, an IPv6 address or a host name, without a scheme and with a port only when it is not 443 (`192.168.1.1:8443`, `[fd00::1]:8443`). An IPv6 zone id (`%`) is rejected.
3. Enter the API key and select **Test Connection**. The check reads the Network version and the sites of the console. When the console has several sites, choose the one to read.
4. The console's certificate is self-signed, so your browser normally warns about it; open `https://<console address>` once and read the certificate details from that warning page or the padlock. Compare that SHA-256 fingerprint with the one HomeBlaze shows here, and tick the confirmation box only once they match, then save.

The certificate key is pinned on first connection; see [Certificate Trust](#certificate-trust) for how it is trusted and how to accept a new one.

## Creating an API Key

Any API key of the console works. HomeBlaze only reads, so a read-only key is recommended: it limits what the key can do should it ever leak. The steps below create one.

The official API has no read-only key scope: a key gets the rights of the admin who creates it. The UniFi interface does not let a View Only admin create a key, so the key is created while the admin has full rights, and the admin is set back to View Only afterwards. The key keeps only read access. This is what makes the key read only, so check it afterwards, see [Checking the Key](#checking-the-key). A key created under an admin that stays Full Admin can change the network.

1. In the UniFi OS settings, create a local admin, for example `homeblaze`, and enable **Restrict to local access only**. A dedicated admin keeps the key apart from your own account.
2. Give that admin the role **Full Admin** for the **Network** application.
3. Log in to the console as that admin.
4. Open **Settings > Control Plane > Integrations** and select **Create API Key**. Give it a name, for example `HomeBlaze`.
5. Copy the key. The console shows it only once.
6. Log in with your own account again and set the admin's role for the Network application back to **View Only**.
7. Enter the key in HomeBlaze only. Do not store it anywhere else.

Treat the key as a secret in its own right. Even a read-only key can read the Wi-Fi passphrases through the API. HomeBlaze never requests the Wi-Fi details that contain them and never logs the key, and the key is stored as a secret in the configuration.

If the admin is deleted or its rights change, the key stops working, see [Troubleshooting](#troubleshooting).

## Checking the Key

Check that the key is read only before you rely on it, and repeat the check after Network application updates. A community report describes a key that kept write rights after the admin was downgraded on another version.

The check sends a request that would create a firewall zone, but with an empty body, so it creates nothing in either case. Find the id of the site first:

```
curl -k -H "X-API-Key: <key>" https://<console>/proxy/network/integration/v1/sites
```

The response lists the sites with their `id`. Then send the empty request:

```
curl -k -X POST -H "X-API-Key: <key>" -H "Content-Type: application/json" -d '{}' https://<console>/proxy/network/integration/v1/sites/<site id>/firewall/zones
```

| Status | Meaning |
|---|---|
| 403 | The key is read only. This is the expected answer. |
| 400 | The key can write: the console accepted the request and only rejected the empty body. Revoke the key and create a new one as described above. |
| 401 | The key is wrong or revoked. |

`-k` skips the certificate check of the console's self-signed certificate; use it only on your own network.

## Discovery

The Discover page of the create dialog finds consoles with the discovery request of UniFi devices: a 4-byte broadcast to UDP port 10001 of the local network. A console answers with its name, model, MAC address and Network version, and is listed with them. Any host on the network can answer, so the name, model and version are read without control and format characters and cut to 64 characters. Only devices that report a Network version are listed, which leaves out switches and access points. A console that is already added is recognized by its MAC address, once the subject is connected, or by its host address.

The broadcast reaches only the network the HomeBlaze host is in. A console in another VLAN, or HomeBlaze in a container on a bridge network, does not see it; enter the address by hand then.

## Configuration

| Property | Type | Default | Description |
|---|---|---|---|
| `Name` | string | `UniFi Console` | Title |
| `HostAddress` | string | | IP address or host name of the console, with a port when it is not 443. Empty stops the subject. An IPv6 zone id is not supported. |
| `ApiKey` | string | | The API key, stored as a secret; a read-only key is recommended |
| `Site` | string | | Internal reference (such as `default`), name or id of the site to read, ignoring case; a site whose internal reference matches is chosen before one whose name does, and that before one whose id does. Empty reads the only site; a console with several sites needs it. The setup dialog stores the internal reference, else the id, so renaming the site does not break it. |
| `PublicKeyPin` | string | | Base64 SHA-256 of the trusted certificate's public key. Empty trusts the key the console presents next and stores it. |
| `PollingInterval` | TimeSpan | 30 seconds | How often the console is polled, see [Requests per Poll](#requests-per-poll) |
| `RetryInterval` | TimeSpan | 30 seconds | Wait after a failed connection |

Both intervals accept 5 seconds to 1 hour; a value outside that range is clamped, and zero or less uses the default.

```json
{
  "$type": "Namotion.Devices.UniFi.UniFiConsole",
  "name": "UniFi Console",
  "hostAddress": "192.168.1.1",
  "apiKey": null,
  "site": null,
  "publicKeyPin": null,
  "pollingInterval": "00:00:30",
  "retryInterval": "00:00:30"
}
```

Changing `HostAddress` clears everything the subject holds from the previous console, including the remembered clients. When the edit dialog changes it, the dialog also asks for the API key again and removes the stored one, see [Secret Configuration](../development/building-subjects/properties.md#secret-configuration).

## Status

| `Status` | When | `StatusMessage` |
|---|---|---|
| Stopped | `HostAddress` empty | "No host address configured" |
| Starting | Connecting | "Connecting..." |
| Running | Polling | Empty; "Data may be stale (n of 3): ..." after failed polls; or a warning when the trusted certificate could not be saved |
| Error | No API key, invalid address, connection failed, key rejected, key not allowed to read, certificate changed, site not found or unreadable data | The cause, see [Troubleshooting](#troubleshooting) |

## Subject Model

```
UniFiConsole
├── Devices[MAC]                 adopted devices: gateway, switches, access points
│     ├── Ports[index]           Ethernet ports
│     ├── Radios[band]           access point radios
│     ├── Clients[MAC]           the present clients whose uplink is this device
│     └── Devices[MAC]           the devices whose uplink is this device
├── Clients[MAC]                 every client seen, present or not
├── Networks[id]                 networks (VLANs)
│     ├── Clients[MAC]           the present clients in this network
│     └── WifiNetworks[id]       the enabled Wi-Fi networks that serve this network
└── WifiNetworks[id]             Wi-Fi networks (SSIDs)
```

Devices and clients are keyed by MAC address in upper case, so their paths stay stable across restarts. Networks and Wi-Fi networks are keyed by their UniFi id, which survives renames. Ports are keyed by their index and radios by their band: `2.4GHz`, `5GHz` or `6GHz`. Two radios on one band are named `5GHz` and `5GHz 2`. `Devices`, `Clients`, `Networks` and `WifiNetworks` of the console own their subjects; the other collections list the same subjects again. A device whose uplinks lead back to itself, for example while a mesh access point changes its parent during a poll, is not listed in the `Devices` of any device of that loop, so the tree never contains a device below itself; its `UplinkDeviceName` and `UplinkDeviceMacAddress` still show what the console reports. See [Shared Child Subjects](../development/building-subjects/modeling.md#shared-child-subjects) for the general rule.

Only clients with a valid MAC address are modeled. A client without one, such as a VPN or Teleport client, or with a MAC address that does not parse, is only counted in `RemoteClientCount`.

## Interfaces

| Subject | Interfaces |
|---|---|
| `UniFiConsole` | `IConfigurable`, `IMonitoredService`, `IConnectionState`, `INetworkHost`, `IHubDevice`, `ITitleProvider`, `IIconProvider`, `ILastUpdatedProvider` |
| `UniFiDevice` | `IDeviceInfo`, `ISoftwareState`, `INetworkAdapter`, `IConnectionState`, `IUptimeState`, `ITemperatureSensor`, `ITitleProvider`, `IIconProvider` |
| `UniFiClient` | `IPresenceSensor`, `INetworkClient`, `ITitleProvider`, `IIconProvider` |
| `UniFiNetwork` | `ITitleProvider`, `IIconProvider` |
| `UniFiWifiNetwork` | `ISwitchState` (read only), `ITitleProvider`, `IIconProvider` |
| `UniFiPort`, `UniFiRadio` | `ITitleProvider`, `IIconProvider` |

## State

### UniFiConsole

| Property | Description |
|---|---|
| `ApplicationVersion` | Version of the Network application |
| `MacAddress` | MAC address of the gateway device. Shown only when exactly one device is the gateway. |
| `DeviceCount`, `ConnectedDeviceCount` | All devices and the online ones |
| `ClientCount`, `PresentClientCount` | All clients seen and the ones the console lists now |
| `RemoteClientCount` | Clients the console lists without a valid MAC address, such as VPN and Teleport clients |
| `PresentedPublicKeyPin` | The key the console presents while it is not the trusted one |
| `PresentedCertificateFingerprint` | SHA-256 fingerprint of that certificate, the form browsers show, to compare before accepting it in the edit dialog |

### UniFiDevice

| Property | Unit | Description |
|---|---|---|
| `Name`, `Model`, `Manufacturer` | | Identity; the manufacturer is always Ubiquiti |
| `Kind` | | `Gateway`, `Switch`, `AccessPoint` or `Unknown`, see [How It Works](#how-it-works) |
| `State`, `IsConnected` | | The state (`Online`, `Offline`, `PendingAdoption`, `Updating`, `GettingReady`, `Adopting`, `Deleting`, `ConnectionInterrupted`, `Isolated` or `IncorrectTopology`; empty when the console reports none or one this version does not know) and whether it is `Online` |
| `SoftwareVersion`, `IsFirmwareUpdatable` | | Firmware version, and whether the official API reports an update |
| `AvailableSoftwareUpdate` | | The firmware version an available update installs, from the internal API; also empty while the `stat/device` request fails, so then it does not mean that the device is up to date |
| `Temperature` | °C | Temperature of a device with a sensor, from the internal API |
| `IpAddress`, `MacAddress` | | Addresses; for the gateway the IP address is its WAN address, as the API reports it |
| `Uptime` | | Time since the device started |
| `CpuUtilization`, `MemoryUtilization` | % | Load |
| `UplinkTransmitRate`, `UplinkReceiveRate` | Mbit/s | Current traffic towards and from the uplink |
| `UplinkDeviceName`, `UplinkDeviceMacAddress` | | The device this device uses as its uplink, empty for the gateway or when the uplink is not a device of the site |
| `ClientCount` | | Present clients connected to the device |

### UniFiPort

| Property | Unit | Description |
|---|---|---|
| `Index`, `State`, `Connector` | | Port number, link state (`Up` or `Down`) and connector type (`Rj45`, `Sfp`, `SfpPlus`, `Sfp28` or `Qsfp28`); the state and connector are empty when the console reports none or one this version does not know |
| `Speed`, `MaximumSpeed` | Mbit/s | Negotiated link speed (empty unless the port is up) and maximum link speed |
| `PoEStandard`, `PoEState` | | Power over Ethernet standard (such as `802.3at`) and state (`Up`, `Down` or `Limited`, empty when unknown) |
| `PoEPower` | W | Power the port delivers over PoE, from the internal API |

### UniFiRadio

| Property | Unit | Description |
|---|---|---|
| `Band`, `Channel`, `ChannelWidth`, `Standard` | MHz for the width | Radio settings |
| `TransmitRetries` | % | Share of transmissions that were retries; empty when the device has several radios on the band, because the API does not tell their statistics apart |

### UniFiClient

| Property | Description |
|---|---|
| `IsPresent` | Whether the console lists the client; empty after a restart until the first successful poll |
| `Name`, `IpAddress`, `MacAddress` | Identity. The name is often a generated vendor name with a MAC suffix. |
| `IsPrivateMacAddress` | Whether `MacAddress` is locally administered: a private address, which a phone or computer may replace with a new one, or the address of a virtual adapter |
| `IsWireless`, `ConnectionType` | How it is connected: `Wired`, `Wireless`, `Vpn` or `Teleport`. `IsWireless` is empty for `Vpn` and `Teleport`, and both are empty when the console reports none or a type this version does not know. |
| `ConnectedSince`, `LastSeen` | When the connection started, and the time of the last poll that listed the client |
| `UplinkDeviceName`, `UplinkDeviceMacAddress` | The device the client is connected to, empty while absent |
| `NetworkName`, `VlanId` | The network of the client, empty while absent or when unknown, see [How It Works](#how-it-works) |
| `WifiNetworkName` | The Wi-Fi of a wireless client, empty when the console does not tell it, see [How It Works](#how-it-works) |
| `SignalStrength` | Signal strength of a wireless client in dBm, from the internal API; empty while absent |
| `DevicePath` | Path of the subject of this device, see [Linked Devices](#linked-devices) |

The `Name`, `MacAddress`, `IpAddress`, `IsPresent`, `LastSeen` and `WifiNetworkName` of a client are plain values, not secrets, so every role that reads them shows them, `reader` included and so `/mcp` by default. With their history they tell when each phone, and so its owner, is at home. Hide the clients from guests and `/mcp` clients with a rule on the tab "Deny" of their role, such as `guest` or `mcp-reader`, with the types `Namotion.Devices.UniFi.UniFiClient` and the actions `read` and `history`, as for [the location of vehicles](../administration/authorization.md#location-of-vehicles). Add a second rule with the types `Namotion.Devices.UniFi.UniFiConsole`, `Namotion.Devices.UniFi.UniFiDevice` and `Namotion.Devices.UniFi.UniFiNetwork`, the paths `**/ClientCount` and `**/PresentClientCount` and the same actions: these counts include the hidden clients, and the property panel, history and `/mcp` show them.

### UniFiNetwork

| Property | Description |
|---|---|
| `Id`, `Name`, `VlanId` | Identity |
| `IsEnabled`, `IsDefault` | Whether the network is enabled and the default one |
| `Subnet` | CIDR notation, empty when the console reports none |
| `IsIsolated`, `HasInternetAccess` | Isolation and internet access, empty when the console does not report them |
| `FirewallZoneName` | The firewall zone of the network |
| `ClientCount`, `WifiNetworkNames` | Present clients and the sorted SSIDs of the enabled Wi-Fi networks that serve the network |

### UniFiWifiNetwork

| Property | Description |
|---|---|
| `Id`, `Ssid` | Identity |
| `IsOn` | Whether the Wi-Fi is enabled; read only |
| `NetworkName`, `VlanId` | The network the Wi-Fi joins its clients to |
| `Bands`, `SecurityType` | Bands it is broadcast on and the security type (`Open`, `Wpa2Personal`, `Wpa2Enterprise`, `Wpa3Personal`, `Wpa3Enterprise`, `Wpa2Wpa3Personal` or `Wpa2Wpa3Enterprise`; empty for a type this version does not know) |

## How It Works

The console is polled every `PollingInterval`, read only. A poll reads the clients, devices, networks, Wi-Fi networks and firewall zones, each across all its pages; a list whose page reports another offset than the one requested, or that does not end within 1000 pages, fails the poll. It then reads the details and statistics of every device, the details of every network and the two lists of the internal API. Finally it applies one snapshot to the existing subjects in place. A response body larger than 32 MB fails its request. A failed detail or statistics request of a single item leaves that item's values empty; a failed list fails the poll, and so does a rejected API key on any request of the official API, or a rejected certificate on any request. The Wi-Fi details are never requested, because they contain the Wi-Fi passphrases, and the client refuses such a request before it is sent. A poll that lists a key twice in one collection is rejected with an error that names the collection and the key, and changes nothing. A device without a valid MAC address fails the poll with an error that ends with `The device '<id>' has no valid MAC address.`

The API lists only connected clients. HomeBlaze keeps the clients it has seen, so a client that leaves reads as absent rather than disappearing. `IsPresent` changes only on a successful poll: true when listed, false when not. A failed poll keeps the last value. A client keeps its last name, IP address and time last seen while absent.

### Requests per Poll

A poll sends 8 + 2 × devices + networks GET requests: 6 that read the application version and the lists (one more per further page of 200 items), 2 per device (details and statistics), 1 per network (details) and the 2 requests of the internal API. At most 4 of the per-item and internal requests run at the same time, over one kept-alive connection. A site with 5 devices and 3 networks makes 21 requests per poll, about 0.7 per second at the default interval of 30 seconds; a site with 50 devices makes about 110. A shorter interval multiplies this, so keep it at the default unless presence must be noticed sooner.

### Device Kind

The `gateway` and `accessPoint` features of a device decide its kind, otherwise the `switching` feature makes it a switch. Some gateways, such as the UCG Fiber, report only `switching`. When no device reports the `gateway` feature, the only online device without an uplink is taken as the gateway. With none or several such devices, no device is the gateway. When the details of a device without the `gateway` or `accessPoint` feature cannot be read in a poll, its uplink is unknown: it keeps the kind it had (`Unknown` when it is new) and is not taken as the gateway. The console's `MacAddress` is the gateway's, and is shown only when exactly one device is the gateway.

### Network and Wi-Fi of a Client

- **Network** and **VLAN** come from the network whose IPv4 subnet contains the client's IP address. A client in no subnet, or in several, has none.
- **Wi-Fi network** of a wireless client is the one the internal API reports. Without it, it is set only when the client's network is served by exactly one enabled Wi-Fi network. A Wi-Fi serves the network it joins its clients to, which for a Wi-Fi on the default network is the default network, and the networks of its preshared keys. When two SSIDs share a VLAN, their wireless clients have none.

### Values from the Internal API

The official API lacks a few values, so they are read from the internal API of the Network application, which the UniFi web interface uses. Every poll sends two more GET requests through the same connection, with the same API key and pinned certificate: `stat/device` and `stat/sta` below `/proxy/network/api/s/<site>/`, where `<site>` is the internal reference of the site, such as `default`.

| Request | Values |
|---|---|
| `stat/device` | `Temperature` (devices with a sensor) and `AvailableSoftwareUpdate` of a device, `PoEPower` of a port |
| `stat/sta` | `WifiNetworkName` and `SignalStrength` of a wireless client |

The internal API is not documented and can change with any firmware update; it was checked with Network 11.1.61. Each request is optional: when it fails, for example with an error status (also a rejected API key), a response that cannot be read or a timeout, only the values it provides are empty for that poll. Only a rejected certificate fails the poll, as it does for any request. An empty `AvailableSoftwareUpdate` therefore does not tell that a device is up to date while `stat/device` fails; `IsFirmwareUpdatable` comes from the official API and still tells whether an update is available. A warning is logged when a request starts failing and an information line when it works again. The `stat/device` response also carries device secrets, so only the fields above are read, and no response is ever logged or stored. The fixture recorder does not record these requests either; their test responses are written by hand.

### Known Clients

So that presence survives a restart, the clients seen are kept in a JSON file in the `UniFi` folder under the data directory. Its name is the canonical path of the subject with every character other than a letter, a digit, `-` and `_` replaced by `_`, plus `.json`: the path `Devices/UniFi.json`, for example, gives `UniFi/Devices_UniFi_json.json`. Two consoles whose paths differ only in replaced characters share a file, so give them distinct names. A console that is renamed or moved starts a new file, and the old one stays. It holds only the MAC address, name, time last seen and the id of the site of each client. On start, every kept client appears with `IsPresent` empty (unknown), so a restart does not report everyone as away, and the first successful poll sets it.

The file is saved when a client appears, leaves or is dropped, when the site changes, at most once a day otherwise to refresh the time last seen, and when the subject stops. It is not written on every poll. A client that has not been listed for 30 days is dropped from the file and the model, so rotating private MAC addresses do not pile up. The clients of a file written for another site are discarded. Without a data directory, nothing is kept. A console created in the create dialog starts before it has a canonical path; its file is read and written from the first poll after it has one.

### Linked Devices

After each poll, a client's `DevicePath` points to the subject of the same device: a subject that reports the client's MAC address (`INetworkAdapter`), else a connected subject (`INetworkHost` with `IConnectionState`) whose IP address, or the first label of whose host name, matches the client's IP address or the first label of its `Name`, which is its host name unless renamed on the console. A client that several subjects match is not linked. A `UniFiDevice` is an `INetworkAdapter`, so a client entry of another router integration for a UniFi switch links to the switch. The console and its own devices are never matched, and client entries of router integrations (`INetworkClient`), including `UniFiClient`, are never matched, so a UniFi console and another router integration, such as a FRITZ!Box, can run side by side.

### Certificate Trust

The console's certificate is self-signed, so its public key, not its certificate chain, is what gets checked against `PublicKeyPin`.

- **No `PublicKeyPin` configured:** the connection trusts the key its first handshake presents, and refuses a later handshake on that connection with a different key. The trusted key is written to `PublicKeyPin` and saved through the subject's configuration storage; when that storage is not available, for example in a standalone host, the key is kept in memory only, and `StatusMessage` carries a warning until a save succeeds, retried on every reconnect.
- **A key other than the configured `PublicKeyPin`:** the connection fails and the key is shown in `PresentedPublicKeyPin` and `PresentedCertificateFingerprint`. Accepting it with **Accept New Certificate** in the edit dialog takes effect once the dialog is saved.

## Network and Firewall

HomeBlaze connects to the console on TCP port 443, or the port in `HostAddress`. Discovery uses a UDP broadcast on port 10001.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| Setup finds no console | The broadcast does not reach the console's network, for example from another VLAN or from a container on a bridge network, or UDP port 10001 is blocked. Enter the address by hand. |
| "Enter the console's IP address or host name without https://, with a port only when it is not 443." | The address has a scheme, a path, a space or an IPv6 zone id, or the port is not 1 to 65535. |
| "No API key configured." | `ApiKey` is empty, so the console is not contacted. |
| "API key rejected. Check the key and that its admin still exists." | The key is wrong or revoked, or its admin was deleted. The next attempt waits 15 minutes, doubling up to 2 hours; saving the configuration retries at once. |
| "The API key cannot read ..." | The key lacks the right to read the named endpoint, for example because the admin's role was changed. Create a new key as described above. |
| "The console returned data HomeBlaze cannot read for ..." | The response does not match what this version of HomeBlaze expects, usually after a Network update. The endpoint is named so the mismatch can be reported. |
| "The UniFi console presented a certificate other than the trusted one..." | The console's certificate key changed; see [Certificate Trust](#certificate-trust). |
| Certificate error right after changing `HostAddress` | After changing the address to another console, accept its certificate (the pinned key belongs to the previous console). |
| "The console lists no sites." | The Network application has no site the key can see. |
| "The console has several sites. Set Site to one of: ..." | Set `Site` to one of the listed names. |
| "Site '...' not found. Sites: ..." | `Site` matches neither the internal reference, the name nor the id of a site; the sites are listed. |
| "Site '...' matches several sites. Set Site to one of: ..." | Several sites share that name; use the internal reference instead. |
| "The snapshot lists the key '...' more than once in the ..." | The console listed one device, client, network or Wi-Fi network twice; the poll is rejected and shown as stale data. |
| "The console returned data HomeBlaze cannot read for devices: The device '...' has no valid MAC address." | The console lists a device without a valid MAC address; the poll fails until the console lists none. |
| "Data may be stale (n of 3)" | A poll failed; after three in a row the connection is reset and retried after `RetryInterval`. |
| A client shows no network | Its IP address is in no subnet or in several. The API reports no VLAN per client. |
| A wireless client shows no Wi-Fi | The internal API did not report it, and its network is served by no Wi-Fi network or by several, see [How It Works](#how-it-works). |
| No temperature, firmware update, PoE power or signal strength | The internal API request failed; the log names the request and the cause, see [Values from the Internal API](#values-from-the-internal-api). |

## Limitations

- The official API lists only connected clients; the clients seen earlier are kept by HomeBlaze, see [Known Clients](#known-clients).
- No switch port per client.
- The API reports no WAN status. The gateway's `IpAddress` is its WAN address.
- Clients without a valid MAC address, such as VPN and Teleport clients, are only counted in `RemoteClientCount`.
- Presence is delayed by up to `PollingInterval`: the API has no push.
- No firewall policies or ACL rules yet.
- One subject reads one site.

## Follow-ups

- Firewall policies and ACL rules, so reachability between networks can be answered.
- More values from the internal API: switch port and VLAN per client, first seen, offline clients, WAN status and external IP address.
- Fewer requests per poll on large sites, by reading device and network details less often than the statistics.
- Widgets and a topology view.
- Live updates.

## Regenerating the Client

The API client in `Namotion.Devices.UniFi/Client/Generated` is generated with Kiota from the spec of the Network version in `Client/Spec`, and is internal. To move to a newer Network version:

1. Open `https://<console>/proxy/network/api-docs/integration.json` in a browser with a logged-in session. The console serves the spec to a session only, not to an API key.
2. Save it as `Client/Spec/unifi-network-integration-<version>.json`, delete the old file and update the file name in `Client/Generate.ps1`.
3. Run `Client/Generate.ps1`. It patches a copy of the spec first (numeric schemas with string enum values lose the enum, which otherwise breaks parsing at runtime, and every operation gets error responses that carry the API's code and message), then runs the pinned Kiota tool.
4. Review the patch output and the resulting diff, then run the tests. When a response of a new version no longer parses, add an explicit patch to the script.

## References

- [UniFi developer documentation](https://developer.ui.com/)
