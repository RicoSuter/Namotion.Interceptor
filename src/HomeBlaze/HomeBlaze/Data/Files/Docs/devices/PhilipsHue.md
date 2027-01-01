---
title: Philips Hue
icon: Lightbulb
---

# Philips Hue

The Philips Hue integration connects to a Hue Bridge on the local network and exposes all discovered devices as subjects in the object graph. It supports lights (including dimming, color, and color temperature), rooms and zones with grouped controls, motion sensors with presence/temperature/light level, and button devices with reactive event streams.

## Configuration

### HueBridge Properties

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `BridgeId` | string? | null | Bridge identifier from discovery |
| `HostAddress` | string? | null | Optional IP address or host name of the bridge, tried before the search |
| `AppKey` | string? | null | Authentication key from Link button registration (secret) |
| `PollingInterval` | TimeSpan | 60s | Interval of the device set reconciliation poll |
| `RetryInterval` | TimeSpan | 30s | Retry interval on connection failure |

Both intervals accept 5 seconds to 1 hour; a value outside that range is clamped, and zero or less uses the default.

The bridge shows its connection in these properties:

| Property | Description |
|----------|-------------|
| `IsConnected` | Whether the bridge is connected. Commands need this connection |
| `IsEventStreamConnected` | Whether the event stream for live updates is connected. Without it, values only change with the next poll. A connection that died in the network still shows as connected for about a minute |
| `EventStreamStatusMessage` | Why the event stream is not connected while the bridge is |

### JSON Configuration

```json
{
  "$type": "Namotion.Devices.Philips.Hue.HueBridge",
  "bridgeId": "MY_BRIDGE_ID",
  "hostAddress": "192.0.2.10",
  "appKey": "MY_APP_KEY",
  "pollingInterval": "00:01:00",
  "retryInterval": "00:00:30"
}
```

## Setup

### Bridge Discovery

When `HostAddress` is configured, each connection attempt tries this address first. It reads the bridge ID from the config resource of the bridge, without the `AppKey`, and uses the address only when the ID matches the configured `BridgeId`. When the address is invalid, does not give a valid answer within 5 seconds, or belongs to another bridge, a warning is logged and the search below runs. The connection therefore recovers when DHCP gives the bridge another address, as long as the search can reach the bridge. The configured `HostAddress` stays as it is, so update it when the address has changed. When it changes in the edit dialog, the dialog removes the stored `AppKey`, see [Secret Configuration](../development/building-subjects/properties.md#secret-configuration), and asks for a new one: press the Link button on the bridge and click "Pair" in the edit dialog, which gets a new `AppKey` from the bridge at the new address once it reports the bridge ID shown in the form, then save. "Pair" also replaces a kept `AppKey`, such as after the bridge was reset. Changing `BridgeId` in the edit dialog removes the stored `AppKey` the same way, because the key goes to whichever host reports that ID. Alternatively, leave `HostAddress` as it is and let the search below find the bridge. The bridge ID check finds an address that has gone to another bridge, but it is no protection against a device that pretends to be the bridge, because the certificate of the bridge is not checked.

`HostAddress` is an IP address or a host name, optionally with a port (443 by default), without `https://` and without a path. Enclose an IPv6 address in brackets, such as `[2001:db8::1]`. Set it when the server and the bridge are in different subnets or VLANs: SSDP and the network scan do not reach the bridge there, mDNS needs a reflector, and the Philips discovery endpoint needs internet access. HTTPS from the server to the bridge must be allowed.

Without `HostAddress`, or when it does not lead to the bridge, the bridge tries each locator in turn until one reports the configured `BridgeId`: the Philips discovery endpoint, mDNS, SSDP (5-second budget each), then a local network scan (30-second budget). Each locator runs under its own timeout and a failure is kept local to it, so one locator being unavailable does not end the discovery. This matters in practice: the discovery endpoint answers 429 once it has been asked too often, and on macOS the mDNS locator can never bind port 5353 because the system resolver holds it.

### Link Button Registration

To register with a bridge:

1. Open the Hue Bridge setup component in the HomeBlaze UI
2. Press the physical **Link** button on the Hue Bridge
3. Select the discovered bridge from the list
4. The component checks that the bridge at its address reports the selected bridge ID, then calls the registration API to obtain an `AppKey`
5. `BridgeId`, `HostAddress` and `AppKey` are saved automatically

### Manual Configuration

If you prefer manual setup, set `BridgeId` (the bridge identifier printed on the hardware or found via the Hue app) and `AppKey` (obtained from the Hue API registration endpoint) directly in the JSON configuration file. `HostAddress` is optional.

## Discovery

The Discover page of the create dialog finds Hue bridges over mDNS (`_hue._tcp`), without asking the Hue cloud. A bridge that is already added is recognized by its bridge ID. Its setup page still asks you to press the Link button.

## Devices

### Lights (`HueLightbulb`)

Each Hue light is exposed as a `HueLightbulb` subject implementing `ILightbulb`, `IBrightnessController`, `IColorController`, `IColorTemperatureController`, and `IPowerSensor`.

**Capabilities** vary by model:

| Capability | Description |
|------------|-------------|
| On/Off | All lights support on/off control |
| Dimming | Most lights support brightness 0-100% (On/Off lights excluded) |
| Color | Color-capable models expose RGB hex color |
| Color Temperature | White ambiance and color models expose warm-to-cool range (normalized 0-1) |

**Operations:**

| Operation | Description |
|-----------|-------------|
| `TurnOnAsync` | Turn the light on |
| `TurnOffAsync` | Turn the light off |
| `SetBrightnessAsync` | Set brightness (0 = turn off, otherwise turns on and sets level) |
| `SetColorAsync` | Set RGB color by hex string |
| `SetColorTemperatureAsync` | Set color temperature (normalized 0-1 range) |

**Power consumption** is estimated per model when the light is on. Standby power is 0.5W when connected but off:

> **Note:** Power values represent the full rated wattage of each model. Actual power consumption varies with brightness level, but per-model dimming curves are not documented by Philips, so the estimate does not scale with brightness.

| Model  | Power (W) | Lumen | Socket      |
|--------|-----------|-------|-------------|
| LWA001 | 9         | 806   | E26/E27     |
| LCA008 | 13.5      | 1600  | E26/E27     |
| LCT015 | 9.5       | 808   | E26/E27     |
| LCT003 | 6.5       | 300   | GU10        |
| LCL001 | 25        | 1600  | n/a (strip) |
| LST002 | 20        | 1600  | n/a (strip) |
| LTG002 | 5         | 350   | GU10        |

See the full model table in the `HueLightbulb` source code for all supported models.

### Rooms and Zones (`HueGroup`)

Rooms and zones are exposed as `HueGroup` subjects implementing `ILightbulb`, `IBrightnessController`, `IColorController`, `IColorTemperatureController`, and `IVirtualSubject`.

**Grouped controls:**

| Operation         | Behavior                                                |
|-------------------|---------------------------------------------------------|
| On/Off            | Sent to the grouped light resource (all lights at once) |
| Brightness        | Sent to the grouped light resource                      |
| Color             | Delegated to each individual light in the group         |
| Color Temperature | Delegated to each individual light in the group         |

**Aggregation logic:**

- `Lumen` is the sum of all member lights' lumen output
- `Color` and `ColorTemperature` show the majority value only if all lights share the same value
- `Brightness` comes from the grouped light resource, falling back to majority if unavailable

Lights referenced by rooms and zones are the same `HueLightbulb` instances owned by the bridge. A single light can appear in both a room and a zone.

### Motion Sensors (`HueMotionDevice`)

Motion sensors are exposed as `HueMotionDevice` subjects implementing `IPresenceSensor`, `ITemperatureSensor`, `ILightSensor`, and `IBatteryState`.

| Property       | Type     | Description                                                             |
|----------------|----------|-------------------------------------------------------------------------|
| `IsPresent`    | bool?    | Whether motion is currently detected                                    |
| `Temperature`  | decimal? | Ambient temperature in degrees Celsius (null if sensor reports invalid) |
| `Illuminance`  | decimal? | Light level in lux (null if sensor disabled)                            |
| `BatteryLevel` | decimal? | Battery level as 0-1 fraction                                           |
| `IsBatteryLow` | bool?    | Whether the bridge reports the battery as low or critical; without a battery state of the bridge, whether the level is at most 10 % |

### Button Devices (`HueButtonDevice`)

Button devices (dimmer switches, tap switches, etc.) are exposed as `HueButtonDevice` subjects implementing `IBatteryState`, with child `HueButton` subjects for each physical button. Like a motion sensor, a button device reports `BatteryLevel` and `IsBatteryLow`.

Each `HueButton` implements `IMultiPressButtonDevice` and `IObservable<ButtonEvent>` for reactive event streaming.

**Button state mapping:**

| Hue Event              | ButtonState   |
|------------------------|---------------|
| `initial_press`        | `Down`        |
| `repeat`               | `Repeat`      |
| `short_release`        | `Release`     |
| `long_release`         | `LongRelease` |
| `double_short_release` | `Release`     |

A double press is reported as `Release` with `PressCount` 2, a single short press with `PressCount` 1, a press held long as `LongRelease` with `PressCount` 1, and `ButtonEvent.PressCount` carries the same count.

**Duplicate prevention:** Button state changes are only emitted when the `ButtonChangeDate` from the Hue API is newer than the one of the last emitted change, so a report delivered twice, or an older report that the poll applies after the event stream, is ignored. A report from the event stream that is older than the last emitted one by more than 5 minutes is emitted, because the bridge clock moved back, for example after a reboot before its time sync. A release that follows a release is emitted, because the bridge may drop the `initial_press` of a press. Repeat events are deduplicated so consecutive `Repeat` states don't fire redundant events. After release events (`Release`, `LongRelease`), the state automatically resets to `None`. A press the event stream missed is recovered by the next poll, up to one polling interval late and with the event time of its delivery. Right after a bridge reboot with a clock jump, a press from before the reboot may be reported once more.

**Reactive stream:** Subscribe to `IObservable<ButtonEvent>` on any `HueButton` to receive events with the button reference, state, timestamp, and device ID.

### Generic Devices (`HueDevice`)

Devices that don't match any recognized type (not a light, motion sensor, or button device) are exposed as `HueDevice` subjects implementing `IUnknownDevice`, `IConnectionState`, and `IMonitoredService`. They provide basic device metadata (product name, model ID, manufacturer, software version, certification status) and Zigbee connectivity state.

## Real-Time Updates

### Event Stream (SSE)

The Hue Bridge publishes real-time updates via Server-Sent Events (SSE). The `HueBridge` subscribes to this event stream and applies incremental updates to device subjects using JSON merge. Supported event types include `light`, `button`, `grouped_light`, `motion`, `temperature`, `light_level`, `device_power`, and `zigbee_connectivity`. Events that cannot be read are logged as a warning and skipped, and the next poll gets their changes.

The connection is checked with TCP keep-alive while no events arrive, so that a connection that died in the network, for example because a router restarted, is found after about a minute.

### Polling Cycle

As a backup to the event stream, a full state refresh runs every `PollingInterval` (default 60s), and at once when the event stream is connected again. This catches any updates that may have been missed by the event stream (e.g., during brief disconnections). Its eleven resource requests are issued one at a time rather than concurrently, because the bridge rate limits a burst and answers the excess with a 429 and an HTML error page. A resource the bridge returns unchanged since the previous poll is not deserialized again and, unless the event stream changed it since, raises no change. An answer with a failure status, with errors in place of data, or without a data list fails the poll rather than reading as a bridge without devices.

## Resilience

### Auto-Reconnect Behavior

The bridge runs in a reconnect loop inside `ExecuteAsync`:

1. If `BridgeId` or `AppKey` is missing, the bridge enters an error state and waits for configuration changes via `IConfigurable.ApplyConfigurationAsync`
2. On successful connection, it starts the event stream and polling loop in parallel
3. If the event stream is lost, polls and commands continue and the event stream connects again by itself, at most once per `RetryInterval`. A press of a button in the meantime can arrive late or be missed
4. A failed poll is tolerated: the connection is kept until three consecutive polls fail. It is then torn down, and the bridge is searched again after `RetryInterval`. A bridge that is gone or has a new address is therefore found after about three times the `PollingInterval`
5. A configuration change ends the wait for missing configuration. It does not interrupt an existing connection or the wait for the next attempt: a changed `BridgeId`, `HostAddress` or `AppKey` is used from the next connection attempt

### Failure Modes and Recovery

| Failure                     | Behavior                                                                                                  |
|-----------------------------|-----------------------------------------------------------------------------------------------------------|
| Missing configuration       | Enters error state with message "Bridge not configured. Set BridgeId and AppKey." Waits for config change |
| Bridge not found on network | Retries discovery every `RetryInterval` (default 30s)                                                     |
| Event stream unavailable    | `EventStreamStatusMessage` shows why. Polls and commands continue, and the event stream connects again by itself |
| Poll errors                 | Logged as warning, connection kept; torn down and retried after three consecutive failures                |
| Host shutdown               | Graceful stop via `CancellationToken`, status set to Stopped                                              |

## Known Limitations

- **Scenes** are not yet exposed. The Hue API supports activating scenes per room/zone, but this is not currently integrated.
- **Entertainment API** (streaming for light sync) is not supported.
- **Power aggregation** on rooms/zones is not available. The bridge exposes a `CombinedPower` property that sums the estimated power of the bridge and all lights (the only Hue devices with a power estimate); rooms and zones only group lights, so they are not added again. Group-level aggregation is not provided.

## Troubleshooting

### Bridge not found

If the bridge is not discovered on the network:

- Verify the bridge is powered on and connected to the same network
- Check that `BridgeId` matches the bridge identifier (visible in the Hue app under Settings > Hue Bridges)
- Ensure mDNS/UPnP is not blocked by the network
- Set `HostAddress` when the bridge is in another subnet or VLAN, and check the log for a warning about this address

### Registration failed

If Link button registration fails:

- Press the Link button within 30 seconds before attempting registration
- Ensure the bridge firmware is up to date
- Check that HTTPS connections to the bridge are not blocked

### Lights not updating

If lights show stale state:

- Check the `IsConnected` property on the bridge and individual devices
- Check the `IsEventStreamConnected` property on the bridge. While it is `false` and the bridge is connected, `EventStreamStatusMessage` shows why
- Zigbee connectivity issues are reported per-device via `IConnectionState.IsConnected`
- Devices with `Status = Error` and `StatusMessage = "Device disconnected"` have lost Zigbee communication with the bridge
