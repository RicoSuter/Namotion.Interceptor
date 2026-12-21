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

After a failed poll, HomeBlaze reconnects at once if an earlier poll on the same connection succeeded. Otherwise, or when connecting fails, it waits for the retry interval or until the settings are saved.

## API Token

By default, anyone on the local network can read the switch and turn its relay on or off through its HTTP API. `AllowTurnOff` only keeps HomeBlaze from turning it off. To keep other devices and programs from using the API, for example on a switch that measures equipment that must stay powered, set the optional API token, which the switch then requires with every request. The switch does not issue the token, you choose it. The API has no documented user name or password. On a tested switch, setting the token also made its web interface inaccessible. The myStrom API documentation describes the token only for requests to this API, and this may vary by model and firmware, so do not rely on it to protect the web interface. Also do not rely on it to block the button on the switch or the myStrom app, which was not tested.

HomeBlaze sends the token in the `Token` header of every request to the switch, except the check described below, and no such header while `ApiToken` is empty. To set a token:

1. Choose a long, random token, different for each switch.
2. Keep a copy of the token in a safe place, such as a password manager, because HomeBlaze does not show it again.
3. Open the web interface of the switch at its IP address in a browser, or with **Open Web UI** in the settings. Check its other settings first, because you may not be able to open it again after the next step.
4. Choose **Advanced** in its menu, keep **Enable REST API** checked, enter the token under **Token (optional)** and click **Save**. The labels may vary by firmware. The **Password** field on the start page is for the WiFi network, not the token.
5. Enter the same token in the settings of the switch in HomeBlaze and save. It is used at once. Between steps 4 and 5, HomeBlaze cannot read the switch.

If the two tokens do not match, HomeBlaze cannot access the switch. When a token is set in HomeBlaze, every connection also reads `/report` once without it. If the switch answers with a report, it does not require the token: the switch shows an error and is not polled, so that a token that was never set on the switch does not look like protection. HomeBlaze checks again after the retry interval, or at once when the settings are saved.

Once the token is set, the web interface, and with it **Open Web UI**, may no longer be accessible. The myStrom API documentation does not say how to change or remove the token then. Removing it in HomeBlaze does not remove it from the switch.

## Operations

| Operation | Description |
|-----------|-------------|
| `TurnOn` | Turns the relay on |
| `TurnOff` | Turns the relay off (respects `AllowTurnOff` flag) |

The operations need a running switch: while it is stopped, they fail with an error instead of sending the request.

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

The switch exposes a local HTTP API on port 80, which an [API token](#api-token) can protect:

| Endpoint | Purpose |
|----------|---------|
| `GET /info` | Device information (MAC, firmware, network), read on connect and again when the uptime falls, so a restart after a firmware update shows the new version |
| `GET /report` | Power, relay state, temperature, energy |
| `GET /api/v1/temperature` | Detailed temperature with compensation |
| `GET /relay?state=1` | Turn relay on |
| `GET /relay?state=0` | Turn relay off |
