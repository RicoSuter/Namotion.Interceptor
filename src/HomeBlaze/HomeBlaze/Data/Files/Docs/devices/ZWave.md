---
title: Z-Wave
icon: Hub
---

# Z-Wave

Connects to a Z-Wave network through a USB stick on this machine or through a stick behind a network bridge such as ser2net. One `ZWaveHub` owns the connection and shows every node of the stick's network as a `ZWaveDevice`, with one child subject per capability: switches, dimmers, roller shutters, meters, sensors, alarms, buttons, battery and tamper. Z-Wave devices describe themselves, so the hub builds the subjects from what the interview of each device finds, keeps them current from the commands the devices send, and turns operations such as turning a switch on into Z-Wave commands.

## Supported Devices

- 500 series USB sticks with the Serial API, tested with the Aeotec Z-Stick Gen5. Other sticks with the same Serial API should work.
- A stick behind a network bridge that forwards the serial port over TCP, such as ser2net.
- Devices without security. S0 and S2 encryption are not supported yet, so the command classes that a securely included device only accepts encrypted cannot be used.

Inclusion and exclusion are not supported yet. Add a device with the stick's own button or with another controller, then use **Reconnect** on the hub (replugging the stick or restarting HomeBlaze also works): the hub reads the network when it connects, then shows the new device and interviews it. Saving the hub without a change does not connect again.

## Setup

1. Plug in the stick, or start the network bridge.
2. In the subject browser, create a **Z-Wave hub**.
3. Choose **USB stick on this machine** and pick the port from **Ports found**, or enter it. On Linux, prefer the `/dev/serial/by-id/...` path, which stays the same when the stick is plugged into another USB port, over `/dev/ttyACM0`, which can change.
4. Or choose **Network bridge (ser2net)** and enter the host and TCP port of the bridge.
5. Keep the two options on unless you have a reason, see [Wake-Up Destination and Lifeline](#wake-up-destination-and-lifeline).

The hub connects as soon as it is saved. On the first connect it reads the stick's home ID, stores it in its configuration, and interviews every device.

## Configuration

### ZWaveHub Properties

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `PortName` | string? | null | Serial port of the stick, such as `/dev/serial/by-id/usb-0658_0200-if00` or `COM3` |
| `Host` | string? | null | Host of a network bridge, instead of a serial port |
| `Port` | int | 0 | TCP port of the network bridge, 1 to 65535 |
| `SetWakeUpDestination` | bool | true | The interview makes the controller the wake-up destination of sleeping devices |
| `ConfigureLifeline` | bool | true | The interview adds the controller to a device's lifeline when it is missing |
| `HomeId` | uint? | null | Home ID of the network the device configurations belong to; set from the stick at the first connect |
| `DeviceConfigurations` | dictionary | empty | Per node ID: `Name` (the title instead of the model) and `IsHidden` |

Set either `PortName` or `Host` and `Port`, not both. Without a connection the hub shows an error that says what to set.

A changed `Name` applies at once. A changed connection, option, home ID or `IsHidden` makes the hub connect again at once.

### JSON Configuration

```json
{
  "$type": "Namotion.Devices.ZWave.ZWaveHub",
  "portName": "/dev/serial/by-id/usb-REPLACE-WITH-YOUR-STICK-if00",
  "host": null,
  "port": 0,
  "setWakeUpDestination": true,
  "configureLifeline": true,
  "homeId": null,
  "deviceConfigurations": {
    "20": { "name": "Washing machine plug", "isHidden": false },
    "31": { "name": null, "isHidden": true }
  }
}
```

### Names and Hidden Devices

The **Devices** tab of the hub's edit dialog lists every node of the network with its model and status, and the entries of nodes that are no longer in the network. The list stays current while the dialog is open, also when the hub connects meanwhile. The **Hub** tab has the connection and the options, and a red dot marks it while its values are not valid, which also disables **Save**. A name and the hidden flag can also be set in the edit dialog of a device. Both are stored in the hub's `DeviceConfigurations`, because a device has no configuration of its own.

A hidden device gets no subject, and the hub sends its node nothing, not even during the interview. A node that left the network loses its subject at the next connect; its entry in `DeviceConfigurations` stays until it is removed in the hub's edit dialog, which shows it as "not in the network" while the hub is connected to the stick of the configured network. The **Devices** tab shows the nodes of the last connection.

Saving the hub's edit dialog changes only what was edited there: the connection as a whole, each of the two options and each row of the **Devices** tab. What was saved meanwhile in the edit dialog of a device or in another browser tab is kept, such as the name of another row. An edited row replaces the whole entry of its device, the name and the hidden flag. A row edited back to its current values is not changed. While the stick belongs to another network, the edit dialog of a device shows no name and refuses to save one, as the entries belong to the configured network.

## Home ID

Every Z-Wave network has a home ID, which the stick keeps in its memory. The hub stores it in `HomeId` at the first connect. When the hub later finds a stick with another home ID, such as another stick or a stick that was reset, it reports that the stick belongs to another network and does not apply the names and hidden devices, as they belong to other devices. The hub then replaces every device and component, as the node IDs of the other network name other devices, see [Removed Devices](#removed-devices). Either plug in the right stick, or check **Use the stick's network** above the tabs of the hub's edit dialog to apply the configuration to the new network: this clears `HomeId`, so the hub takes the new home ID at the next connect. Setting `homeId` to `null` in the JSON file does the same.

The hub shows the home ID masked, with only its last byte, so that a screenshot does not identify the network.

## Hub State

| Property | Description |
|----------|-------------|
| `IsConnected`, `Status`, `StatusMessage` | Whether the stick is connected, and the error or warning when not |
| `Manufacturer`, `Model`, `ProductCode` | The stick, from its identity and the device database |
| `SoftwareVersion`, `LibraryVersion` | The Serial API version and the Z-Wave library version of the stick |
| `MaskedHomeId`, `IsHomeIdMismatch` | The masked home ID of the stick, and whether it differs from `HomeId` |
| `NetworkNodeIds` | The node IDs of the network at the last connect, also of hidden devices, without the controller |
| `AliveDeviceCount`, `AwakeDeviceCount`, `AsleepDeviceCount`, `DeadDeviceCount`, `UnknownStatusDeviceCount` | The devices by status |
| `CompleteInterviewCount`, `InterviewInProgressCount`, `GivenUpInterviewCount` | The interview progress |
| `LifelineMissingDeviceCount` | The devices whose lifeline misses the controller, so that they send no updates on their own |

The hub widget shows the connection, the counts and the warnings.

### Hub Operations

| Operation | Description |
|-----------|-------------|
| Reconnect | Closes the connection and connects again at once, also during the wait before a reconnect, which reads the node list of the stick again; the devices that stay keep their subjects |

## Devices

Each node of the network except the controller and the hidden ones is a `ZWaveDevice` in the hub's `Devices`, keyed by node ID.

| Property | Description |
|----------|-------------|
| `Title` | The configured name, else the device database label and the node ID, such as "PAN11 (20)", else "Node 20" |
| `Manufacturer`, `Model`, `ProductCode` | From the device database, else the manufacturer name for the manufacturer ID; the product code is `manufacturer:type:id` in hexadecimal |
| `SoftwareVersion` | The firmware version |
| `BasicDeviceClass`, `GenericDeviceClass`, `SpecificDeviceClass`, `IsListening` | The protocol information of the node |
| `Status` | Alive, Awake, Asleep, Dead or Unknown |
| `IsConnected` | True for Alive, Awake and Asleep while the stick is connected |
| `InterviewStage`, `InterviewOutcome` | How far the interview is, and whether it is complete, waiting for the device or given up |
| `IsLifelineMissing` | Whether the device's lifeline misses the controller, null when unknown |
| `LastUpdated` | The time of the last command the device sent |

### Operations

| Operation | Description |
|-----------|-------------|
| Ping | Sends a No Operation frame and returns whether the device acknowledged it |
| Refresh | Reads the current values again; a sleeping device answers at its next wake-up. Available once the interview of the device is complete, as only then are its values known |
| Interview Again | Starts the interview of the device again, for example after a firmware update, and returns once it started; `InterviewStage` and `InterviewOutcome` show its progress |
| Set Configuration Parameter | Writes a configuration parameter as the device's manual describes it: number 0 to 255, a signed value, size 1, 2 or 4 bytes. The pane asks for these values and then writes them without another confirmation; the form in the edit dialog of the device asks for one |

A configuration value is signed: 1 byte holds -128 to 127, 2 bytes -32768 to 32767 and 4 bytes -2147483648 to 2147483647. A manual that lists an unsigned value above that range, such as 200 for 1 byte, means the same bytes, which are entered minus 256 for 1 byte (200 becomes -56), minus 65536 for 2 bytes and minus 4294967296 for 4 bytes. A value that does not fit its size is refused before anything is sent.

The operations are in the pane of the device in the subject browser, and are available while the stick is connected. The edit dialog of a device has three tabs:

- **General**: the name and the hidden flag.
- **Device**: the product code and firmware, the device database entry (manufacturer, model, manual, and the inclusion, exclusion, reset and wake-up instructions) and the lifeline warning.
- **Configuration**: a form to set a configuration parameter, which checks the number and the value for the size and asks for confirmation before it writes. While the write waits for a sleeping device, the tab says so. Closing the dialog cancels the write.

A request to a sleeping device waits for its next wake-up, at most 10 minutes, and then fails. A request to a dead device is still sent, so that a device that was powered again can be reached; when it fails, the error says that the device is presumed dead.

### Removed Devices

The hub removes the device of a node that is hidden or left the network, and every device when the stick belongs to another network. A removed device can no longer be used, as its node ID may name another node now: its requests, also those of its components, and saving its name or hidden flag fail with an error such as "Device 20 is no longer part of the hub.", and nothing is sent. An edit dialog that is still open for it disables **Set**; close it and open the dialog of the device that has the node ID now.

## Components

A device gets one child subject per capability that its interview finds. Most dictionaries are keyed by the endpoint, which is 0 for the device itself and 1 and up for the channels of a multi-channel device. Readings are null until the device reports them.

When a device has endpoints, the device itself (endpoint 0) gets components only for capabilities that no endpoint has, so that a multi-channel device does not show every value twice. A report of the device itself for a capability that only one endpoint has goes to that endpoint. Battery, tamper and buttons belong to the device and take reports from any endpoint.

### Switches (`Switches`, `ZWaveSwitch`)

`IPowerRelay` with `IsOn`, `TurnOnAsync` and `TurnOffAsync`, from Binary Switch. A device of the binary switch class without Binary Switch gets a switch from Basic.

### Dimmers (`Dimmers`, `ZWaveDimmer`)

`ISwitchDevice`, `IBrightnessController` and `IBrightnessState`, from Multilevel Switch on devices that are no motor control. `Brightness` is the level divided by 99, and `IsOn` is a level above 0. Turning on restores the last level, and brightness 0 turns the dimmer off. A device of the multilevel switch class without Multilevel Switch gets a dimmer from Basic.

### Roller Shutters (`RollerShutters`, `ZWaveRollerShutter`)

`IRollerShutter`, from Multilevel Switch on motor control devices (Window Covering, or Multilevel Switch with a motor control specific class). `Position` is 0 for open and 1 for closed, the inverse of the Z-Wave level. `ShutterState` and `IsMoving` are known only from devices that report the target value and duration (Multilevel Switch version 4 and later), and are null otherwise. Open, close and stop are operations.

### Meters (`Meters`, `ZWaveMeter`)

`IPowerMeter`, from electric Meter reports. `MeasuredPower` in W is the last import power minus the last export power, where a power report other than 0 in one direction sets the other direction to 0, so a meter that reports only the active direction shows no stale value of the other. `TotalImportedEnergy` and `TotalExportedEnergy` are in Wh. Other meter types and scales, such as voltage, current or gas, go to `Sensors`.

### Measurements

| Dictionary | Class | Contract | Source |
|------------|-------|----------|--------|
| `TemperatureSensors` | `ZWaveTemperatureSensor` | `ITemperatureSensor` | Air temperature, Fahrenheit converted to Celsius |
| `HumiditySensors` | `ZWaveHumiditySensor` | `IHumiditySensor` | Relative humidity in percent, as 0 to 1 |
| `LightSensors` | `ZWaveLightSensor` | `ILightSensor` | Illuminance in lux |
| `RainSensors` | `ZWaveRainSensor` | `IRainSensor` | Rain rate in mm/h (inches converted), `IsRaining` while the rate is above 0, and the General purpose value of the same endpoint as `TotalRain` in mm |
| `CarbonDioxideSensors` | `ZWaveCarbonDioxideSensor` | `ICarbonDioxideSensor` | CO2 in ppm |

### Binary States

| Dictionary | Class | Contract | Source |
|------------|-------|----------|--------|
| `DoorSensors` | `ZWaveDoorSensor` | `IDoorSensor` | Access Control door open and closed, Binary Sensor door/window (detected is open) |
| `PresenceSensors` | `ZWavePresenceSensor` | `IPresenceSensor` | Home Security motion detection, Binary Sensor motion |
| `WaterLeakSensors` | `ZWaveWaterLeakSensor` | `IWaterLeakSensor` | Water alarm leak detected, Sensor Alarm water, Binary Sensor water |
| `SmokeSensors` | `ZWaveSmokeSensor` | `ISmokeSensor` | Smoke alarm, Sensor Alarm smoke, Binary Sensor smoke |
| `CarbonMonoxideSensors` | `ZWaveCarbonMonoxideSensor` | `ICarbonMonoxideSensor` | CO alarm, Sensor Alarm CO, Binary Sensor CO |

An idle notification of the state, or of the whole notification type, clears motion, water leak, smoke and carbon monoxide. Test and silenced events of a smoke or CO alarm change nothing.

### Tamper (`Tamper`, `ZWaveTamperSensor`)

`ITamperSensor`, from the Home Security cover and tampering events and from Binary Sensor tamper. An idle notification clears it, and as some devices send none, it also resets 5 minutes after the last tamper event.

### Battery (`Battery`, `ZWaveBattery`)

`IBatteryState`, from Battery reports of any endpoint. `BatteryLevel` is 0 to 1, and `IsBatteryLow` is true at 10 % or less. A device that reports its low battery warning (0xFF) has `IsBatteryLow` true and `BatteryLevel` null.

### Buttons (`Buttons`, `ZWaveButton`)

`IMultiPressButtonDevice` and `IObservable<ButtonEvent>`, keyed by the scene number, from Central Scene notifications.

| Central Scene key attribute | ButtonState | PressCount |
|-----------------------------|-------------|------------|
| Key Pressed 1x to 5x | `Release`, then `None` | 1 to 5 |
| First Key Held Down | `Down` | |
| Second Key Held Down | `Repeat` | |
| Key Released | `LongRelease` | |

A held key without a further Key Held Down within 400 ms (60 seconds when the device uses Slow Refresh) ends with `LongRelease`, so a lost release does not leave the button held. A press while a hold is open first ends the hold. A notification with the same sequence number as the last one is a retransmission and is dropped. `ButtonEvent.DeviceId` is `zwave/{nodeId}/buttons/{scene}`.

### Generic Notifications and Sensors

A notification also updates the entry of its type in `Notifications` (`ZWaveNotification` with `NotificationType`, `Event`, `EventLabel` and `Status`), when the entry exists or its report is allowed to create it. This includes the version 1 alarms and the Sensor Alarm types without a component. The key is `"{endpoint}-{Type}"`, such as `"0-AccessControl"`, `"0-Alarm{type}"` for a version 1 alarm and `"0-SensorAlarm{type}"`.

Measurements without a contract go to `Sensors` (`ZWaveSensor` with `SensorType`, `Value` and `Unit`). A Multilevel Sensor entry is named after its sensor type, such as `"0-Voltage"` (an unknown type is `"0-Type{n}"`), a meter entry after the meter type and quantity, such as `"0-ElectricVoltage"`, and a Binary Sensor entry `"0-Binary{Type}"` with the value 1 or 0.

## Interview and Node Cache

The hub interviews each device once: its protocol information, manufacturer, versions, command classes, endpoints and what each command class supports. These static facts are kept in `ZWave/NodeCache/` of the data folder, keyed by home ID, so that after a restart the hub only reads the current values. Readings are not cached and are null until the device reports or the refresh reads them. Components are created when the interview of a device is complete; capabilities whose supported values the device cannot report (older command class versions) get their component from the first report, also from one that only clears an alarm. The exception is an idle notification for the whole Home Security type: it does not say whether the device detects motion or tampering, so it clears the presence and tamper components that exist and creates none.

A sleeping device is interviewed and refreshed when it wakes up, which can take hours for some devices; press its button to wake it up sooner. The interview of a device that does not answer is given up after five attempts and shows as given up; the next connect or **Interview Again** starts it again.

## Wake-Up Destination and Lifeline

These are the only writes the interview makes to a device:

- **Wake-up destination** (`SetWakeUpDestination`): a sleeping device sends its wake-up notification only to its wake-up destination. Without the controller as the destination, the hub never learns when the device is awake, so it cannot interview or refresh it.
- **Lifeline** (`ConfigureLifeline`): the lifeline is association group 1, the devices a device sends its reports to. A device whose lifeline misses the controller sends no updates on its own, and the hub only learns a value when it reads it.

Both are on by default, as most devices need them to work with a new controller. They apply to every device of the hub; turn them off when another controller manages the devices and their settings should stay as they are. A device whose lifeline misses the controller shows a warning in its widget and its edit dialog, see [A device never updates on its own](#a-device-never-updates-on-its-own).

## Known Limitations

These features are not supported yet and may follow later:

- **Adding and removing devices**, also a device that failed, see [Supported Devices](#supported-devices) for how to add one.
- **Replacing a failed device** with a new one that takes over its node ID. Add the new device on its own instead. It gets its own node ID, so set its name again and update what points to the old device, such as pages and automations.
- **Rebuilding routes** (healing the network), for example after devices were moved. The hub sends its commands with automatic routing, so the stick tries other routes when it cannot reach a device on the known one.
- **S0 and S2 encryption**, see [Supported Devices](#supported-devices).

## Troubleshooting

### The hub cannot open the serial port

On Linux the user that runs HomeBlaze needs access to the port, usually through the `dialout` group: `sudo usermod -aG dialout <user>`, then log in again. In a container, pass the device through. Another program that holds the port, such as another Z-Wave controller software, also blocks it.

### The port changed after replugging

`/dev/ttyACM0` can become `/dev/ttyACM1` when the stick is plugged in again. Use the `/dev/serial/by-id/...` path, which **Ports found** lists first.

### A device never updates on its own

Check `IsLifelineMissing`. When it is true, turn on the lifeline option of the hub, then run **Interview Again** in the pane of the device in the subject browser. A sleeping device only sends updates when it wakes up or detects something.

### A device stays at an interview stage

A sleeping device continues its interview when it wakes up; wake it up with its button, as its manual describes. A device that is out of range or without power shows Dead; bring it back and use **Interview Again**.

### The hub says the stick belongs to another network

See [Home ID](#home-id).

## Implementation Details

- The hub uses the Z-Wave SDK `Namotion.ZWave`, which implements the Serial API, the interview, the node cache and the command classes.
- After a connection failure the hub connects again after 3 seconds, doubling up to 5 minutes, and resets the delay after a successful connect. A configuration change that needs a new connection connects at once.
- The device and component subjects are kept across reconnects to the same network and bound to the new connection, so pages, automations and history keep pointing at the same subjects. A stick with another home ID replaces every device and component.
- The SDK raises its events one at a time on its dispatch loop, and all components change there, except the timed reset of the tamper sensor and of a held button, which guard their own state.
