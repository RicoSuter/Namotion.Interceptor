---
title: Shelly Gen2 Device
icon: Hub
---

# Shelly Gen2 Device

Integration for Shelly Gen2+ smart home devices using the **Gen2 RPC API** over HTTP and WebSocket. Switches, covers, energy meters, inputs and temperature sensors are discovered automatically from the device status. Gen1 devices are **not supported**, because they use a different REST API; they are detected and reported with an error message.

## Supported Devices

Any Shelly Gen2+ device is supported. Components are discovered dynamically from the `/rpc/Shelly.GetStatus` response:

| Device | Components |
|--------|------------|
| Plus 1/1PM | switch:0, input:0 |
| Plus 2PM (switch mode) | switch:0,1, input:0,1 |
| Plus 2PM (cover mode) | cover:0, input:0,1 |
| Pro 3EM (triphase profile) | em:0, emdata:0, temperature:0 |
| Plus Uni | switch:0,1, input:0,1,2 (counter) |
| Plus Plug S | switch:0 (with power metering) |

Unknown component types (for example `light:0`, `dimmer:0`, and the `em1:N` / `pm1:N` meters of the Pro 3EM monophase profile, Pro EM and Plus PM Mini) are ignored. Such devices still work, only the unsupported components are skipped.

## Discovery

The Discover page of the create dialog finds Shelly devices of the second generation and later over mDNS (`_shelly._tcp`) and shows each one with the name you gave it, or its device ID when it has none. A named device announces itself twice, under its device ID and under its name, and is listed once, under its name. The device ID is taken only from an announced name in its shape, such as `shellyplus1pm-a8032ab12345`; a device that announces only its name is listed under that name and its address. A device that is already added is recognized by the device ID the subject read from it once connected, or, while it has not or when the device announced no ID, by its host address. A device that moved to another address before its subject connected since HomeBlaze started shows as new on the Discover page.

## Configuration

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Name` | string | "" | Display name (falls back to the device name from the API) |
| `HostAddress` | string | null | Device IP address or hostname |
| `Password` | string | null | Optional password of the device, stored as a secret. See [Authentication](#authentication) |
| `PollingInterval` | TimeSpan | 15 seconds | Normal polling rate |
| `RetryInterval` | TimeSpan | 30 seconds | Delay before reconnecting after a connection or poll error |
| `IsPhaseNettedEnergyScriptEnabled` | bool | false | Lets HomeBlaze create, update and run the phase netted energy script on the device, see [Phase Netted Energy Counters](#phase-netted-energy-counters-optional) |
| `IsBluetoothRelayEnabled` | bool | false | Lets HomeBlaze create, update and run the Bluetooth relay script on the device, which forwards the broadcasts of Shelly BLU devices, see [Bluetooth Relay for BLU Devices](#bluetooth-relay-for-blu-devices-optional) |

## Authentication

The password is optional and only needed when authentication is enabled on the device. The username is always `admin`. Firmware 1.0.2 or later is required, because older firmware would accept the polls but reject the commands.

To protect a device, start with one that is not critical:

1. Enable authentication on the device and keep a copy of the password in a safe place, such as a password manager. Until the next step, HomeBlaze shows that the device requires a password and cannot control it.
2. Save the same password in HomeBlaze. The form never shows a stored password: an empty field keeps it, and a changed host address removes it unless you enter it again. If you only change `hostAddress` in the configuration file, the password is kept and used for the new address.
3. Check that the device is connected, that the status also updates right after a change on the device (WebSocket) and that its commands work.

To change the password, change it on the device first and then in HomeBlaze. It applies when it is saved, without a restart. In between, commands can fail.

- **Wrong password**: The status shows that the device rejected the password. HomeBlaze tries it again after about 30 seconds and then about every 5 minutes, because firmware 2.0.0 and later delays requests after repeated failures. In between, commands fail without being sent. A poll or a stop tries the password again, but no command that could start a movement does. Saving the settings lets the next poll or stop try it at once.
- **Password not required**: If a password is set but authentication is disabled on the device, the status shows an error and HomeBlaze does not poll the device, so that a password that was forgotten on the device does not look like a protected device. HomeBlaze checks this every time it connects. If authentication is disabled while the device is connected, it only shows the next time HomeBlaze connects, for example after a restart, saving the settings or a failed poll. Enable authentication on the device, or remove the password.
- **Missing password**: The status shows that the device requires a password. Until one is set, HomeBlaze does not poll the device and only reads `/shelly`, which needs no authentication. Commands are still sent once, but the device rejects them.
- **Too many requests (429) with a password**: The status shows an error and polling pauses for 5 seconds, doubling up to 5 minutes. A connected device stays connected, commands are still sent, and Stop stays available even when the device was not connected before, so that a moving cover can be stopped if the device accepts the command.
- **WebSocket only**: If only the WebSocket cannot authenticate, `IsWebSocketConnected` is `false`, `WebSocketStatusMessage` shows why, a warning is logged and its retries pause. Polling and commands continue. When other clients keep sending requests without the password, the device can delay the WebSocket for several minutes, also after they stop.
- **Protection of the password**: HomeBlaze only answers SHA-256 digest challenges and never sends the password itself. With a password, it does not follow redirects and uses no proxy, so the redirect to HTTPS (`enhanced_security`) is not supported. HTTP is not encrypted: others on the network can still read the status and commands, and can use captured traffic to try to guess a weak password offline.

## Device State

| Property | Description |
|----------|-------------|
| `IsConnected` | Connection status |
| `IsWebSocketConnected` | Whether the WebSocket for live updates is connected and, with a password, logged in. Without it, values only change with the next poll |
| `WebSocketStatusMessage` | Why the WebSocket is not connected while the device is, for example a rejected password or 429 |
| `Status` / `StatusMessage` | Service status and the last error message |
| `LastUpdated` | Time of the last successful poll |
| `DeviceName` | Device name configured on the device |
| `Manufacturer` / `Model` / `ProductCode` | "Shelly", model identifier (for example `SPEM-003CEBEU`) and application (for example `Pro3EM`) |
| `SerialNumber` / `MacAddress` | Device MAC address |
| `Generation` | API generation (2 or higher) |
| `SoftwareVersion` | Current firmware version |
| `AvailableSoftwareUpdate` | Available stable firmware version (beta versions are not reported) |
| `IpAddress` | Ethernet IP when connected by cable (Pro devices), otherwise the WiFi station IP |
| `IsWireless` | `false` on Ethernet, `true` on WiFi, `null` when neither has an IP |
| `SignalStrength` | WiFi RSSI in dBm (`null` on Ethernet) |
| `Uptime` | Device uptime |
| `Switches` / `Covers` / `Inputs` / `TemperatureSensors` / `EnergyMeter` | Child subjects of the discovered components (`EnergyMeter` is null without `em:0`) |
| `PhaseNettedEnergyScript` | The managed phase netted energy script while `IsPhaseNettedEnergyScriptEnabled` is on, otherwise null: `State` (`Pending` until synchronized on the current connection, also after a poll error, `Running`, `Stopped`, `Failed`, `Unsupported`), `StatusMessage` and the device's `ScriptId` |
| `BluetoothRelayScript` | The managed Bluetooth relay script while `IsBluetoothRelayEnabled` is on, otherwise null, with the same properties as `PhaseNettedEnergyScript` |

## Component Types

### Switch (`switch:N`)
| Property | Unit | Description |
|----------|------|-------------|
| `IsOn` | - | Relay state |
| `Source` | - | Source of the last state change, as reported by the device |
| `MeasuredPower` | Watt | Active power (PM models only, null otherwise) |
| `TotalImportedEnergy` | WattHour | Total energy (PM models only) |
| `TotalExportedEnergy` | WattHour | Total returned energy (if reported by the model) |
| `ElectricalVoltage` | Volt | Voltage (if reported by the model) |
| `ElectricalCurrent` | Ampere | Current (if reported by the model) |
| `Temperature` | °C | Internal chip temperature (if reported) |

**Operations:** TurnOn, TurnOff

### Cover (`cover:N`)
| Property | Unit | Description |
|----------|------|-------------|
| `Position` | 0..1 | 0 = fully open, 1 = fully closed |
| `ShutterState` | - | Unknown, Open, Opening, PartiallyOpen, Closing, Closed, Calibrating |
| `IsMoving` | - | Derived from power consumption (> 1 W) |
| `LastDirection` | - | Direction of the last movement |
| `IsCalibrating` | - | `true` when the cover is not calibrated (the device reports no position control); `ShutterState` then shows Calibrating while the cover stands still |
| `Source` | - | Source of the last command |
| `MeasuredPower` | Watt | Active power |
| `TotalImportedEnergy` | WattHour | Total energy |
| `TotalExportedEnergy` | WattHour | Always null (not measured) |
| `ElectricalVoltage` | Volt | Voltage |
| `ElectricalCurrent` | Ampere | Current |
| `ElectricalFrequency` | Hertz | Frequency |
| `PowerFactor` | - | Power factor |
| `Temperature` | °C | Internal chip temperature |

**Operations:** Open, Close, Stop, SetPosition

### Energy Meter (`em:0`)
| Property | Unit | Description |
|----------|------|-------------|
| `MeasuredPower` | Watt | Active power of all phases, positive import, negative export |
| `TotalImportedEnergy` | WattHour | Imported energy, phase netted like a billing meter while the [script](#phase-netted-energy-counters-optional) runs, otherwise the same value as `TotalImportedPhaseEnergy`. See `IsTotalEnergyPhaseNetted` |
| `TotalExportedEnergy` | WattHour | Exported energy, phase netted like a billing meter while the [script](#phase-netted-energy-counters-optional) runs, otherwise the same value as `TotalExportedPhaseEnergy`. See `IsTotalEnergyPhaseNetted` |
| `ApparentPower` | VoltAmpere | Apparent power of all phases |
| `ElectricalCurrent` | Ampere | Sum of the phase currents (not a circuit current, so the meter does not implement `IElectricalCurrentSensor`) |
| `NeutralCurrent` | Ampere | Neutral current |
| `TotalImportedPhaseEnergy` | WattHour | Sum of the per-phase import counters (device lifetime). Phases are split by direction before summing, so the value is too high whenever phases flow in opposite directions |
| `TotalExportedPhaseEnergy` | WattHour | Sum of the per-phase export counters (device lifetime), summed like `TotalImportedPhaseEnergy` |
| `IsTotalEnergyPhaseNetted` | - | `true`: the counters come from the script (a counter can be null after a device reboot until the script publishes, or while it publishes 0 on a device without any energy yet), `false`: they are the per-phase sums, `null`: the source is unknown and both counters are null. See [How HomeBlaze reads the counters](#how-homeblaze-reads-the-counters) |
| `Phases[3]` | - | Per-phase voltage, current, frequency, active power, apparent power (VoltAmpere), power factor, `TotalImportedEnergy`, `TotalExportedEnergy` |

The energy meter has no temperature of its own. On the Pro 3EM, the temperature is reported as a separate `temperature:0` component.

### Input (`input:N`)
| Property | Unit | Description |
|----------|------|-------------|
| `IsActive` | - | Digital input on/off |
| `TotalCount` | - | Pulse count in counter mode (null otherwise) |
| `CountFrequency` | Hertz | Pulse frequency in counter mode |

### Temperature Sensor (`temperature:N`)
| Property | Unit | Description |
|----------|------|-------------|
| `Temperature` | °C | Internal device temperature |

## Interfaces

| Subject | Interfaces |
|---------|------------|
| Device | `IConfigurable`, `IMonitoredService`, `IConnectionState`, `INetworkAdapter`, `INetworkHost`, `ISoftwareState`, `IDeviceInfo`, `IUptimeState`, `IObservable<ShellyBluetoothAdvertisement>` (the relayed Bluetooth broadcasts, not an automation event) |
| Switch | `IPowerRelay`, `IPowerMeter`, `IElectricalVoltageSensor`, `IElectricalCurrentSensor`, `ITemperatureSensor`, `IObservable<SwitchEvent>` |
| Cover | `IRollerShutter`, `IPowerMeter`, `IElectricalVoltageSensor`, `IElectricalCurrentSensor`, `IElectricalFrequencySensor`, `ITemperatureSensor` |
| Energy meter | `IPowerMeter` |
| Energy meter phase | `IElectricalVoltageSensor`, `IElectricalCurrentSensor`, `IElectricalFrequencySensor` |
| Temperature sensor | `ITemperatureSensor` |

## JSON Configuration Example

```json
{
  "$type": "Namotion.Devices.Shelly.ShellyDevice",
  "name": "Living Room Shelly",
  "hostAddress": "192.168.1.x",
  "pollingInterval": "00:00:15",
  "retryInterval": "00:00:30",
  "isPhaseNettedEnergyScriptEnabled": false,
  "isBluetoothRelayEnabled": false
}
```

## Phase Netted Energy Counters (Optional)

Only needed on a Pro 3EM whose import and export counters must match the billing meter, for example with a battery or PV system. Without it, the energy meter's `TotalImportedEnergy` and `TotalExportedEnergy` are the device's per-phase sums (`IsTotalEnergyPhaseNetted` is `false`) and everything else works as described above.

### Why

A three-phase billing meter sums the phase powers first and then splits the sum into import and export. The device's own counters do it the other way round: every phase is split by direction and the phases are added afterwards. When phases flow in opposite directions at the same time, for example a single-phase load while a battery feeds all three phases, both device counters grow although the billing meter counts nothing. The device values stay available as `TotalImportedPhaseEnergy` / `TotalExportedPhaseEnergy` and per phase on `Phases[i]`.

### Requirements

A Pro 3EM in the triphase profile, with a firmware that supports scripts and virtual components (verified on 2.0.1). The script stops after about five minutes if the device has no `emdata:0` component, without creating the components.

### Installation

Turn on `IsPhaseNettedEnergyScriptEnabled` (in the edit dialog: "Manage the phase netted energy script on this device (Pro 3EM)"). After you save, HomeBlaze reconnects at once and synchronizes after the first poll: it creates the script `HomeBlaze: Phase netted energy` on the device, uploads the code shipped with HomeBlaze ([phase-netted-energy.js](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Devices.Shelly/Scripts/Resources/phase-netted-energy.js)), enables "Run on startup" and starts it. The two components appear within seconds, HomeBlaze picks them up after its next poll, and `IsTotalEnergyPhaseNetted` becomes `true`. `PhaseNettedEnergyScript` shows whether the script runs and any error the device reports.

With a password, the script requests use the password of the device like every other request. If the device rejects the password, `PhaseNettedEnergyScript` shows `Failed` with that message and HomeBlaze sends no further script request until it retries after `RetryInterval`; the password itself is tried again only as described in [Authentication](#authentication).

HomeBlaze owns a script only when it is named `HomeBlaze: Phase netted energy` and its first line is the comment `// Managed by HomeBlaze (phase netted energy). ...` that HomeBlaze writes, or its code is empty (an interrupted create). It never changes any other script, with one exception while the setting is on: a single copy is taken over, either a script installed by hand from `phase-netted-energy.js` (recognized by a first line starting with `// Phase netted energy counters for the Shelly Pro 3EM`) or a HomeBlaze script renamed on the device. HomeBlaze renames the copy, uploads the current code and starts it; the counters continue from their published values. If a copy exists next to the HomeBlaze script, or more than one copy exists, HomeBlaze changes nothing and reports `Failed`. A hand copy whose first comment line was removed is not recognized, so delete it before turning the setting on.

The device runs at most three scripts at a time. If three other scripts already run, starting fails and `PhaseNettedEnergyScript` shows `Failed` with the device's message. HomeBlaze starts the script before it enables "Run on startup", so a newly created script is then left uploaded and stopped, but not enabled, and does not compete at the next reboot. An existing script keeps its "Run on startup" setting. HomeBlaze retries after `RetryInterval`.

To install the script by hand instead, leave the setting off:

1. Open the device web interface and create a script under Scripts.
2. Paste the script, save it, and enable "Run on startup".
3. Start the script. The console shows `[phase-netted-energy] version ... started, imported ... Wh, exported ... Wh`, the two components appear within seconds, and HomeBlaze picks them up after its next poll. `IsTotalEnergyPhaseNetted` then becomes `true`.

The script finds the components by name and creates missing ones on a free ID. To create them yourself, add two virtual components of type number named exactly `TotalImportedEnergy` and `TotalExportedEnergy` (any free ID), with `min` 0, a large `max` (for example 999999999999), and not persisted, because a persisted component writes to flash on every publish.

### Updating and Removing

With the setting on, HomeBlaze compares the code on the device with the shipped code at every connect and uploads it again when it differs, so HomeBlaze updates bring script updates and edits made on the device are overwritten. A script stopped on the device, by hand or by itself, is started again at the next connect, which also happens after a transient connection error. A script deleted on the device is created again after `RetryInterval`.

Turning the setting off stops and deletes the script HomeBlaze owns (named `HomeBlaze: Phase netted energy` with its managed first line) at once after you save; a hand-installed or renamed copy stays on the device and keeps running. The components and the stored state stay on the device: `IsTotalEnergyPhaseNetted` stays `true` and the counters stop changing. Turning it on again continues from the counters and books the time in between as one net correction.

For a hand-installed script, replace its code and restart it to update it; it continues from the published values.

For a full removal, also delete both components and the stored state (`http://<host>/rpc/KVS.Delete?key="phase_netted_energy"`). Without the state deletion, a later install continues from the old counters and books the whole time in between as one net correction. As long as the components exist, HomeBlaze keeps reading their last values. After they are deleted, HomeBlaze shows both counters as null until it clears the device state (for example a HomeBlaze restart), then the per-phase sums.

### How the Script Counts

- It integrates the summed phase power every second and publishes the counters every 15 seconds to the components (Wh, rounded to 0.001 Wh).
- Once per minute, when the device counters update, it corrects its net (imported minus exported) against the device net. A correction only affects the counter of the direction that dominated that minute: too little is added, too much is subtracted from the next increments of the same counter (a debt). So the counters only grow, a small measurement offset between the power readings and the device counters does not show up as flow in the other direction, and imported minus exported follows the device net (up to corrections still owed from the last minute).
- It saves its state to the device's KVS on first start and after a device reboot, after a device counter reset, and otherwise once per hour.
- On first install (no stored state) it starts at the device's own lifetime counters, so switching HomeBlaze from the per-phase sums to the script is continuous.
- A script restart while the device keeps running continues from the published values. The energy of the time it was stopped is recovered from the device counters and booked by its sign.
- Resetting the device's energy counters does not reset the script counters, they continue. Device counters that read 0 (briefly at boot, or right after a reset) are skipped instead of being used as a reference.

### How HomeBlaze Reads the Counters

- `Shelly.GetStatus` does not contain virtual components, so on a device with an energy meter every poll also reads `Shelly.GetComponents` while both components exist. WebSocket pushes are not used for them, so HomeBlaze lags the script by up to the publish interval (15 s) plus `PollingInterval` (15 s by default).
- Without both components (or on a firmware without `Shelly.GetComponents`), the counters are the per-phase sums, and the read is repeated only when the device configuration changes (`sys.cfg_rev`), which happens when the components are added.
- If the components disappear after HomeBlaze showed their values, both counters and `IsTotalEnergyPhaseNetted` become null until the components return, so the cumulative series does not jump back to the per-phase sums. Only after HomeBlaze clears the device state (HomeBlaze restart, host address change, or a reconnect where the device did not answer) does a device without the components use the per-phase sums again.
- If the components cannot be read (timeouts, server errors), the current values are kept and the read is retried on every poll. Before the first successful read, both counters and `IsTotalEnergyPhaseNetted` stay null, also when the error persists (the first failure is logged as a warning).
- Right after a device reboot both components report 0 until the script publishes again. HomeBlaze ignores two zeros, a single 0 for a counter that already showed more, and a missing value. An ignored value keeps the script value HomeBlaze shows, or is null when HomeBlaze showed no script value yet (after it cleared the device state, or while switching from the per-phase sums).
- For a hand-installed script (setting off), HomeBlaze cannot tell whether it runs. While it is stopped, the counters stay at their last values and `IsTotalEnergyPhaseNetted` stays `true`; check the script status on the device. With the setting on, `PhaseNettedEnergyScript` shows it.

### Limitations

- On first install, any historic excess of the per-phase counters (phases that already flowed in opposite directions) is carried over once, equally in both counters, so the net stays exact; from then on only phase netted energy is added.
- Within each second the split follows the sampled power, so very short load spikes are not split exactly like the billing meter does.
- After a device reboot (power loss, firmware update), the energy since the last save is recovered from the device counters but booked only by its sign. Both counters then lack the minority-direction energy since the last save (up to about one hour), and both published counters can step back once by that amount. The net stays exact.
- If the script does not run after a device reboot (for example "Run on startup" is off), the counters keep their last values until it runs, or stay null if HomeBlaze cleared the device state in between.
- Editing the configuration of a component (for example its unit or display settings) resets its value to 0 on the device. The script republishes the correct value within 15 seconds, and HomeBlaze ignores the 0 in between. Do not rename the components: HomeBlaze and the script find them only by their exact names.

## Bluetooth Relay for BLU Devices (Optional)

Shelly BLU devices, such as the BLU Button Tough 1, broadcast over Bluetooth LE in the BTHome format. Gen2 Plus devices cannot pair them locally, so HomeBlaze runs a small relay script on any Shelly that hears them and receives the broadcasts over the WebSocket it already holds. The buttons themselves are [Shelly BLU button](ShellyBlu.md) subjects.

Turn on `IsBluetoothRelayEnabled` (in the edit dialog: "Manage the Bluetooth relay script on this device (BLU devices)"). HomeBlaze then creates, updates and runs the script `HomeBlaze: Bluetooth relay` ([bluetooth-relay.js](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/Namotion.Devices.Shelly/Scripts/Resources/bluetooth-relay.js)) with the same ownership, update and removal rules as the [phase netted energy script](#installation) (a hand-installed copy is recognized by a first line starting with `// HomeBlaze Bluetooth relay`), and `BluetoothRelayScript` shows its state. Each managed script is synchronized on its own, so a failing relay does not hold back the phase netted energy script, and the other way round.

The relay needs a `ble` component (a device with Bluetooth), firmware 1.5.0 or newer, and Bluetooth turned on in the device settings. Otherwise `BluetoothRelayScript` shows `Unsupported` with the reason: "The device has no Bluetooth", "Requires firmware 1.5.0 or newer" or "The firmware version is unknown". With a password, the script requests use it like every other request, see [Installation](#installation).

The script scans passively and forwards every broadcast with BTHome service data unchanged as the event `homeblaze_bthome`; HomeBlaze decrypts, parses and removes the duplicates. When the scan stops, the script starts it again after one second. When the scan cannot start because Bluetooth is off, the script prints the reason to its console and stops itself, so `BluetoothRelayScript` shows `Stopped`. HomeBlaze accepts the event from any script, so a relay installed by hand is expected to work as well.

## Troubleshooting

- **"Only Gen2+ Shelly devices are supported"**: The device is Gen1, which uses a different REST API and is not compatible with this integration.
- **Connection timeout** (10 seconds): Verify the IP address and that the device is on the same network.
- **The status mentions the password**: See [Authentication](#authentication).
- **`IsTotalEnergyPhaseNetted` stays `false`**: The components do not exist (the script was never started, so it has not created them), are named differently, only one exists, or the firmware does not support `Shelly.GetComponents`. Check the script console on the device.
- **`IsTotalEnergyPhaseNetted` is `null`**: The components were removed after HomeBlaze showed their values, or `Shelly.GetComponents` has not been read successfully yet (see the HomeBlaze log).
- **`IsTotalEnergyPhaseNetted` is `true` but the counters are null or do not change**: The script does not run, for example after a device reboot with "Run on startup" off, or the setting was turned off. With the setting on, check `PhaseNettedEnergyScript`; otherwise check the script status on the device.
- **`PhaseNettedEnergyScript` or `BluetoothRelayScript` is `Failed`**: `StatusMessage` has the reason, such as more than one copy on the device, a script with the managed name (`HomeBlaze: Phase netted energy` or `HomeBlaze: Bluetooth relay`) that HomeBlaze did not upload, three other scripts already running, no free script slot or memory, or the authentication of the device (see [Authentication](#authentication)). HomeBlaze retries after `RetryInterval`.
- **`PhaseNettedEnergyScript` is `Unsupported`**: The device has no `emdata:0` component (not a Pro 3EM in the triphase profile), or its firmware does not support scripts.
- **`BluetoothRelayScript` is `Stopped`**: Bluetooth is off in the device settings, so the scan could not start; the script console says so. Turn Bluetooth on; HomeBlaze starts the script again at the next connect.
- **`BluetoothRelayScript` is `Unsupported`**: The device has no Bluetooth, or its firmware is older than 1.5.0 or unknown, see [Bluetooth Relay for BLU Devices](#bluetooth-relay-for-blu-devices-optional).

## Implementation Details

### Gen2 RPC API

This integration only uses the Shelly Gen2 RPC API. A device whose `/shelly` response has no `gen` field, or one below 2, is rejected as Gen1.

| Endpoint | Purpose |
|----------|---------|
| `GET /shelly` | Device info (name, model, MAC, generation, firmware) |
| `GET /rpc/Shelly.GetStatus` | Full status of all built-in components (including the energy meter's lifetime counters). Virtual components are not part of it |
| `GET /rpc/Shelly.GetComponents?dynamic_only=true&include=["config","status"]&offset=N` | Names and values of virtual number components (phase netted energy counters), paged. See [How HomeBlaze reads the counters](#how-homeblaze-reads-the-counters) |
| `POST /rpc` with `Script.List`, `Script.GetCode`, `Script.Create`, `Script.PutCode`, `Script.SetConfig`, `Script.Start`, `Script.Stop`, `Script.Delete` | Managed script synchronization at connect, see [Installation](#installation). `Script.List` and `Script.GetCode` are polls, the others are commands |
| `GET /rpc/Switch.Set?id={N}&on=true\|false` | Switch control |
| `GET /rpc/Cover.Open\|Close\|Stop?id={N}` | Cover control |
| `GET /rpc/Cover.GoToPosition?id={N}&pos={0-100}` | Cover position control |
| `ws://{host}/rpc` | WebSocket for real-time push notifications (`NotifyStatus`, and `NotifyEvent` for the `homeblaze_bthome` events of the Bluetooth relay) |

### Sending Commands

Concurrent requests use separate nonces, so a command does not wait for a poll. When it needs a new challenge, it waits while two others answer one. A stop only waits for another stop, for at most a second.

A command is sent a second time only when the device answered 401, which means that it did not execute it. With a password, a command fails instead of being sent, also the first time, if a newer command for the same cover or switch was started before its connection was ready, so that a delayed Open does not start a cover that was already stopped. This does not apply to Stop. A command with an unknown outcome, such as after a timeout or a lost connection, is never repeated. Every command uses a new connection. Polls only read, so a poll whose connection closes without a response is repeated once, except a script request with `POST /rpc`, which fails the script synchronization instead.

### Polling and WebSocket

HTTP polling is the **primary update mechanism**. A single `Shelly.GetStatus` call per cycle retrieves all built-in component states; on a device with an energy meter, a `Shelly.GetComponents` call can follow (see [How HomeBlaze reads the counters](#how-homeblaze-reads-the-counters)). A WebSocket connection runs as a **parallel task** for real-time push updates between poll cycles.

On WebSocket connect, a full `Shelly.GetStatus` request is sent. Afterwards the device sends `NotifyStatus` messages containing only the changed properties of the affected components.

Of the `NotifyEvent` messages, only the `homeblaze_bthome` events of a script are read, see [Bluetooth Relay for BLU Devices](#bluetooth-relay-for-blu-devices-optional); all other events are ignored. A malformed event is logged at debug level and dropped.

If the WebSocket disconnects or fails, polling continues unaffected. The WebSocket reconnects after a 30-second delay. If a poll fails, the device reconnects after `RetryInterval`, except after a 429 (see [Authentication](#authentication)).

When the device cannot be reached at all, its child subjects (switches, covers, inputs, temperature sensors and the energy meter) stay in place and their values become null until it answers again, so widgets and automations that refer to them keep working. A full status replaces the children only when it reports other components, for example after a profile change.

The polling interval decreases to 1 second while any cover is moving (detected via power consumption > 1 W).

### Dynamic Component Discovery

Components are discovered by parsing the JSON keys of the `Shelly.GetStatus` response (for example `"switch:0"`, `"cover:0"`, `"em:0"`). The top level is enumerated for dynamic key discovery, then each component value is deserialized into typed internal DTOs. Unknown component types are ignored, which keeps the integration compatible with new Shelly device types.

### Child Subject Lifecycle

- Child subjects (switches, covers, inputs, etc.) are created on first discovery and updated in place on subsequent polls.
- Arrays are only replaced when the component count changes (for example after a firmware update adds a component).
- Energy meter phases are always 3 (a, b, c), initialized in the constructor and never replaced.

### Partial Updates

WebSocket `NotifyStatus` messages contain only the changed fields of a component. To keep existing values (for example voltage disappearing temporarily during a cover movement), partial updates only overwrite properties that are present in the message. Full poll responses overwrite all properties, except the energy meter's `TotalImportedEnergy` and `TotalExportedEnergy`, which follow the per-phase sums only while `IsTotalEnergyPhaseNetted` is `false`.

For the energy meter, `em:0` and `emdata:0` pushes are applied as full values, because the device always sends all their fields (verified on a Pro 3EM with FW 2.0.1). The device pushes `emdata:0` on its own once per minute, so the lifetime counters update without waiting for the next poll.

If a `NotifyStatus` only mentions one component type (for example `cover:0`), other component types are left untouched.

### Configuration Changes

`IConfigurable.ApplyConfigurationAsync` signals the polling loop via a `SemaphoreSlim`. The loop exits and reconnects with the new configuration. With a password, a changed host address or password takes effect only then, so that a password is never used for the wrong host. When the host address changed, all device state is cleared first (child subjects, including the energy meter, are recreated on the next poll); otherwise the children and counters are kept.
