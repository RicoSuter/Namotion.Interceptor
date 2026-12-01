---
title: myStrom WiFi Switch
icon: Power
---

# myStrom WiFi Switch

The myStrom WiFi Switch is a smart plug with built-in power metering, temperature sensing, and relay control over a local HTTP API.

## Discovery

The Discover page of the create dialog finds myStrom WiFi Switch CH v2 (`WS2`) and Switch EU (`WSE`) devices by the 8-byte announcement each one broadcasts to UDP port 7979 about every 5 seconds, so it listens for about 6 seconds. Other myStrom devices, such as bulbs, buttons and motion sensors, are not listed, and neither are the Switch CH v1 and the Switch Zero, for which the myStrom API documentation does not list the requests the subject polls. A switch announces no name, so it is shown as `myStrom Switch` with the last six digits of its MAC address, such as `myStrom Switch 000010`, together with its type and IP address. Picking one fills in the host address. A switch that is already added is recognized by its MAC address, which the subject reads from the switch once it has connected, or by its host address.

The announcements are broadcasts, so HomeBlaze in a Docker container finds switches only with host networking, and a firewall on the HomeBlaze host must allow inbound UDP on port 7979. When another program holds UDP port 7979 without address reuse, HomeBlaze cannot listen on it and the Discover page shows the myStrom search as failed.

## Configuration

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Name` | string | "" | Display name |
| `HostAddress` | string | null | Device IP address or host name |
| `ApiToken` | string (secret) | null | API token of the switch, see [API Token](#api-token) |
| `AllowTurnOff` | bool | true | Safety flag to prevent relay shutdown |
| `PollingInterval` | TimeSpan | 15 seconds | How often to poll the device |
| `RetryInterval` | TimeSpan | 30 seconds | Delay after connection error |

HomeBlaze connects to the switch directly: it uses no proxy and follows no redirects, so `HostAddress` must be an address that answers the requests itself.

A connection to the device that cannot be established is detected within 10 seconds, for polling and for operations. A poll that the device does not answer within 10 seconds counts as failed, so the switch is shown as an error and reconnected instead of keeping its last values. Operations may take longer than 10 seconds once connected.

When the switch rejects a poll, for example because of a wrong API token, it is shown as an error and retried after the retry interval, or at once when its settings are saved.

## API Token

By default, anyone on the local network can read the switch and turn its relay on or off through its HTTP API. `AllowTurnOff` only keeps HomeBlaze from turning it off. To keep other devices and programs from using the API, for example on a switch that measures equipment that must stay powered, set an API token. The switch does not issue the token: you choose it and enter it in the web interface of the switch, which opens at its IP address in a browser. The switch then requires it with every request. The token is optional, and the API has no documented user name or password. The myStrom API documentation describes the token only for requests to this API, so do not rely on it to block the button on the switch or the myStrom app.

HomeBlaze sends the token in the `Token` header of every request to the switch, and no such header while `ApiToken` is empty. To set a token:

1. Choose a long, random token, different for each switch.
2. Enter it in the settings of the switch in HomeBlaze and save. It is used at once.
3. Enter the same token in the web interface of the switch, under **Advanced > Enable REST API > Token**. The labels may vary by firmware. **Open Web UI** in the settings opens the web interface of the entered IP address in a new tab.

If the two tokens do not match, HomeBlaze cannot access the switch.

When the switch denies access (HTTP status 401 or 403), the status message asks for the token, or asks to check it when one is set. Any other error status shows as a rejected request. `TurnOn` and `TurnOff` fail when the switch rejects them.

- **Storage**: The token is stored in `Data/Secrets.json`, like other secrets, and the JSON file of the switch holds a reference.
- **Settings**: The token is never shown. Leave the field empty to keep it, enter a new one to replace it, or use **Remove the stored API token** to remove it. Saving another IP address removes the stored token unless it is entered again, so that it is never sent to another host.
- **Network**: HomeBlaze uses the API over HTTP, so the token is sent unencrypted. Anyone who can record the traffic between HomeBlaze and the switch can read it, so do not use the token anywhere else.

## Operations

| Operation | Description |
|-----------|-------------|
| `TurnOn` | Turns the relay on |
| `TurnOff` | Turns the relay off (respects `AllowTurnOff` flag) |

## State Properties

| Property | Unit | Description |
|----------|------|-------------|
| `IsOn` | - | Relay state (on/off) |
| `MeasuredPower` | Watt | Current power consumption |
| `TotalImportedEnergy` | WattHour | Energy since the last device boot (restarts at 0 on reboot) |
| `TotalExportedEnergy` | WattHour | Always null (the device does not measure export) |
| `Temperature` | C | Compensated temperature reading |
| `Uptime` | TimeSpan | Device uptime since last boot |
| `IsConnected` | - | Connection status |
| `MacAddress` | - | Device MAC address |
| `FirmwareVersion` | - | Firmware version |
| `DeviceType` | - | Device type identifier (e.g., "WS2") |

## Interfaces

- `IPowerRelay` - relay on/off control
- `IPowerMeter` - measured power and energy
- `ITemperatureSensor` - temperature reading
- `IConnectionState` - connection tracking
- `INetworkAdapter` - network information
- `INetworkHost` - configured host address
- `IMonitoredService` - service status
- `IUptimeState` - device uptime

## JSON Configuration Example

```json
{
  "$type": "Namotion.Devices.MyStrom.MyStromSwitch",
  "name": "Kitchen Switch",
  "hostAddress": "192.0.2.59",
  "allowTurnOff": true,
  "pollingInterval": "00:00:15",
  "retryInterval": "00:00:30"
}
```

## HTTP API

The switch exposes a local HTTP API on port 80. Every request carries the `Token` header when an [API token](#api-token) is set:

| Endpoint | Purpose |
|----------|---------|
| `GET /info` | Device information (MAC, firmware, network), read on connect and again when the uptime falls, so a restart after a firmware update shows the new version |
| `GET /report` | Power, relay state, temperature, energy |
| `GET /api/v1/temperature` | Detailed temperature with compensation |
| `GET /relay?state=1` | Turn relay on |
| `GET /relay?state=0` | Turn relay off |
