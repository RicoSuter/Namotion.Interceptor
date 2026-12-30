---
title: Z-Wave
icon: Hub
---

# Z-Wave

Connects to a Z-Wave network through a USB stick on this machine or through a stick behind a network bridge such as ser2net. One `ZWaveHub` owns the connection and shows every node of the stick's network as a `ZWaveDevice`, with one child subject per capability: switches, dimmers, roller shutters, meters, sensors, alarms, buttons, battery, tamper and the values of other command classes, such as thermostat setpoints. Z-Wave devices describe themselves, so the hub builds the subjects from what the interview of each device finds, keeps them current from the commands the devices send, and turns operations such as turning a switch on into Z-Wave commands.

## Supported Devices

- 500 series USB sticks with the Serial API, tested with the Aeotec Z-Stick Gen5. Other sticks with the same Serial API should work.
- A stick behind a network bridge that forwards the serial port over TCP, such as ser2net.
- Devices without security. S0 and S2 encryption are not supported yet, so the command classes that a securely included device only accepts encrypted cannot be used.

The hub adds and removes devices itself, see [Adding and Removing Devices](#adding-and-removing-devices). A device can also be added with the stick's own button or with another program. Then use **Reconnect** on the hub (replugging the stick or restarting HomeBlaze also works): the hub reads the network when it connects, then shows the new device and interviews it. Saving the hub without a change does not connect again.

## Setup

1. Plug in the stick, or start the network bridge. In Docker, the container needs access to USB sticks first, see [Installation](../administration/installation.md#hardware-and-discovery).
2. In the subject browser, create a **Z-Wave hub**.
3. Choose **USB stick on this machine** and pick the port from **Ports found**, or enter it. On Linux, prefer the `/dev/serial/by-id/...` path, which stays the same when the stick is plugged into another USB port, over `/dev/ttyACM0`, which can change. **Ports found** leaves out the short name of a stick that has such a path.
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
| `ConfigureLifeline` | bool | true | The interview adds the controller to the lifeline of a Z-Wave Plus device when it is missing |
| `ReadLinkDiagnostics` | bool | true | The hub reads and counts the link of each device, see [Link Diagnostics](#link-diagnostics) |
| `HomeId` | uint? | null | Home ID of the network the device configurations belong to; set from the stick at the first connect |
| `DeviceConfigurations` | dictionary | empty | Per node ID: `Name` (the title instead of the model) and `IsHidden` |

Set either `PortName` or `Host` and `Port`, not both. Without a connection the hub shows an error that says what to set.

A changed `Name` applies at once. A changed connection, option, home ID or `IsHidden` makes the hub connect again at once, or once the running operation ended while a device is added or removed.

### JSON Configuration

```json
{
  "$type": "Namotion.Devices.ZWave.ZWaveHub",
  "portName": "/dev/serial/by-id/usb-REPLACE-WITH-YOUR-STICK-if00",
  "host": null,
  "port": 0,
  "setWakeUpDestination": true,
  "configureLifeline": true,
  "readLinkDiagnostics": true,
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

Saving the hub's edit dialog changes only what was edited there: the connection as a whole, each of the two options and each row of the **Devices** tab. What was saved meanwhile in the edit dialog of a device or in another browser tab is kept, such as the name of another row. An edited row replaces the whole entry of its device, the name and the hidden flag. A row edited back to its current values is not changed. If the saved data of an edited row's number was deleted meanwhile, because its device was removed or a new device got the number, that row is not saved and a message says so; all other rows are saved. While the stick belongs to another network, the edit dialog of a device shows no name and refuses to save one, as the entries belong to the configured network.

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
| `NetworkNodeIds` | The node IDs of the network at the last connect and of the devices added since, also of hidden devices, without the controller |
| `AliveDeviceCount`, `AwakeDeviceCount`, `AsleepDeviceCount`, `DeadDeviceCount`, `UnknownStatusDeviceCount` | The devices by status |
| `CompleteInterviewCount`, `InterviewInProgressCount`, `GivenUpInterviewCount` | The interview progress |
| `LifelineMissingDeviceCount` | The devices whose lifeline misses the controller, so that they send no updates on their own |
| `IsPairing` | Whether the stick waits for a device to add, null while that is not known: not connected, or the stick did not confirm STOP |
| `CurrentOperation`, `OperationStep`, `OperationDeadline` | What the hub does with its devices, its step, and when the stick stops waiting for a device |
| `LastOperationResult`, `LastOperationTime` | The result of the last operation and when it ended. They are kept when the hub reconnects, but not when HomeBlaze restarts |
| `OperationBlockedReason` | Why no device can be added or removed now |

The hub widget shows the connection, the counts and the warnings.

### Hub Operations

| Operation | Description |
|-----------|-------------|
| Reconnect | Closes the connection and connects again at once, also during the wait before a reconnect, which reads the node list of the stick again; the devices that stay keep their subjects. Not possible while a device is added or removed |
| Start Pairing | Waits for a device to add, for at most 60 seconds, or starts again while it waits, see [Adding a Device](#adding-a-device) |
| Stop Pairing | Stops waiting, also when **Start Pairing** is about to start again. A device that was already found is still finished |
| Start Removing Device | Asks for confirmation, then waits 60 seconds for a device to remove, see [Removing a Device](#removing-a-device) |
| Stop Removing Device | Stops waiting. A device that was already found is still finished |
| Read Link Diagnostics | Reads the route and the neighbors of every device from the stick's memory, one device after another, see [Link Diagnostics](#link-diagnostics). The result is false when the stick provides neither routes nor neighbors. Available while the stick is connected and a device has a link, which follows the connection: a changed `ReadLinkDiagnostics` applies at the reconnect |

## Adding and Removing Devices

The operations are in the panes of the hub and the device, where `CurrentOperation`, `OperationStep`, `OperationDeadline` and `LastOperationResult` show what happens. Only one runs at a time, and `OperationBlockedReason` says why none can start: the hub is not connected, the stick belongs to another network than the configured one or none is configured, the stick did not confirm STOP or does not support it, it may still remove a failed device, or another operation or the reconnect after it is not complete. A start also fails if the stick's device list differs from the one the hub knows, for example because it was changed with another program; use **Reconnect** first. Commands to other devices keep working meanwhile, but interviews and the reading of current values wait.

### Adding a Device

1. Keep the device close to the stick, and if it was part of another network before, remove it first with **Start Removing Device**, which also works for devices of other networks.
2. Run **Start Pairing** of the hub. The field for the duration can stay empty. The stick then waits 60 seconds, which is also the longest time. If starting takes long, it waits a little shorter, and `OperationDeadline` shows the real end.
3. Start the inclusion on the device, as its manual describes.

**To get more time,** run **Start Pairing** again. The hub then stops the stick and starts pairing again with the new duration, so for a moment the stick waits for no device. If the stick isn't ready yet, the hub waits for that first. If several calls do this at the same time, only the last one counts. Pairing doesn't start again, and the call says so, if:

- a device was found. The stick still finishes with it.
- **Stop Pairing** was used or another operation was started in the meantime.
- stopping the stick takes longer than 10 seconds. It is still being stopped, so try again later.
- the result of the stopped pairing is unclear, or the hub closed the connection in the meantime, for example to apply a setting.

A running **Start Pairing** blocks the other operations of its pane. Until it returns, use **Stop Pairing** in another browser tab, or through an automation or agent.

**The device is added without encryption.** S0 and S2 are not supported, and some devices, such as locks, may not offer all functions without it. To encrypt it later, the device must be removed and added again with a program that supports encryption.

Once the stick assigned a number to the device, the hub deletes the saved name, hidden setting and interview data of an earlier device with this number, and they are not restored if the device can't be added after all. The new device appears at once without a reconnect, and its interview goes before those of the other devices, for at most 2 minutes. If the stick manages the routes of the network, the hub also sets the device's route to the stick. If that fails, it tries once more after the interview, but only for a device that always listens, such as a plug, and only until the next reconnect.

**Battery devices** stay awake only for a short time after they were added. If such a device falls asleep too early, its `InterviewMessage` says so: wake it, usually by pressing its button, and the interview continues.

Automations and agents that are allowed to use the hub's operations can start pairing. They can't start a removal, because it needs a confirmation.

### Removing a Device

1. Update the pages and automations that use the device, as its number can be reused, see [Known Limitations](#known-limitations).
2. Run **Start Removing Device** of the hub and confirm it. The stick waits 60 seconds. If starting takes long, it waits a little shorter.
3. Start the exclusion on the device, as its manual describes.

**The hub reconnects after every removal attempt**, also when nothing was removed, so every device is briefly shown as disconnected. If the device was removed, the hub deletes its subject, name, hidden setting and interview data.

### Removing a Failed Device

For a device that is lost or broken, use **Remove Failed Device** of the device. It is available for dead and sleeping devices. For every other device, use **Start Removing Device**. A hidden device must be shown first.

The hub pings the device once and asks the stick whether it is on its list of failed devices. It is not removed when it answers or is not on the list. The removal can take about 2 minutes, during which commands to other devices wait. The hub reconnects afterwards, unless the device answered, it isn't on the list or the stick refused to start the removal.

**If the result is unclear,** for example because the connection was lost, the stick may still be removing the device. So the hub starts no other operation for about 2 minutes. If the device is still shown after that, or HomeBlaze tells you to reconnect first when you start adding or removing, use **Reconnect**. If the stick removed the device, it is then gone. Its name and hidden setting are kept, as an unclear result deletes nothing.

**Reset a removed device before you ever use it again.** Only the stick forgot it. The device itself still has its old number, which a new device may have by then.

### Results

| Result | What happens |
|--------|--------------|
| The device was added | It appears at once |
| The device is already in the network | Nothing changes, and the hub doesn't reconnect. If the device doesn't work, use **Interview Again** |
| The device was removed | The hub deletes its saved data and reconnects |
| A device was reset, but is not in this network or its number still is | It belonged to another network. Nothing is deleted. If it is not in this network, it can be added now |
| No device was found | Nothing is deleted |
| The failed device was not removed | It answered or the stick could not remove it. Nothing is deleted |
| The result is unclear | For example, the connection was lost or the stick's device list doesn't match what it reported. Nothing is deleted because of it, and the hub reconnects and shows the devices the stick lists |

The hub tells the stick to stop waiting for a device at the end of each operation, when the hub stops and each time it connects. If the stick doesn't confirm this, devices keep working, but none can be added or removed until a later connection confirms it: use **Reconnect**.

Saved data is only deleted while the stick belongs to the configured network, or none is configured. If the deletion can't be saved within 10 seconds, the deleted name and hidden setting are still no longer used, but they can come back after a restart of HomeBlaze if no later save of the hub succeeds. The log has a warning, and the result says so too if this was known in time.

## Devices

Each node of the network except the controller and the hidden ones is a `ZWaveDevice` in the hub's `Devices`, keyed by node ID.

| Property | Description |
|----------|-------------|
| `Title` | The configured name, else the device database label and the node ID, such as "PAN11 (20)", else "Node 20" |
| `Manufacturer`, `Model`, `ProductCode` | From the device database, else the manufacturer name for the manufacturer ID; the product code is `manufacturer:type:id` in hexadecimal |
| `SoftwareVersion` | The firmware version |
| `BasicDeviceClass`, `GenericDeviceClass`, `SpecificDeviceClass`, `IsListening` | The protocol information of the node |
| `Status` | Alive, Awake, Asleep, Dead or Unknown |
| `IsConnected` | True for Alive, Awake and Asleep while the stick is connected, but false for a sleeping device that was never interviewed and has not sent anything since HomeBlaze started |
| `InterviewStage`, `InterviewOutcome` | How far the interview is, and whether it is complete, waiting for the device or given up |
| `IsLifelineMissing` | Whether the device's lifeline misses the controller, null when unknown |
| `InterviewMessage` | What to do so that the device can be read, also shown in its widget: it was just added and fell asleep, or it was never completely read and is asleep, does not answer or was given up. A device that has its components shows nothing while it is interviewed again |
| `LastUpdated` | The time of the last command the device sent |

### Operations

| Operation | Description |
|-----------|-------------|
| Ping | Sends a No Operation frame and returns whether the device acknowledged it |
| Refresh | Reads the current values again; a sleeping device answers at its next wake-up. Available once the interview of the device is complete, as only then are its values known |
| Interview Again | Starts the interview of the device again, for example after a firmware update, and returns once it started; `InterviewStage` and `InterviewOutcome` show its progress |
| Set Configuration Parameter | Writes a configuration parameter as the device's manual describes it: number 0 to 255, a signed value, size 1, 2 or 4 bytes. The pane asks for these values and then writes them without another confirmation; the form in the edit dialog of the device asks for one |
| Read Link Diagnostics | Reads the route and the neighbors of the device from the stick's memory, see [Link Diagnostics](#link-diagnostics). Available while the stick is connected and the device has a link |

A configuration value is signed: 1 byte holds -128 to 127, 2 bytes -32768 to 32767 and 4 bytes -2147483648 to 2147483647. A manual that lists an unsigned value above that range, such as 200 for 1 byte, means the same bytes, which are entered minus 256 for 1 byte (200 becomes -56), minus 65536 for 2 bytes and minus 4294967296 for 4 bytes. A value that does not fit its size is refused before anything is sent.

**Remove Failed Device** removes a device that is lost or broken after a confirmation, see [Removing a Failed Device](#removing-a-failed-device).

The operations are in the pane of the device in the subject browser, and are available while the stick is connected. The edit dialog of a device has four tabs:

- **General**: the name and the hidden flag.
- **Device**: the product code and firmware, the device database entry (manufacturer, model, manual, and the inclusion, exclusion, reset and wake-up instructions) and the lifeline warning.
- **Configuration**: a form to set a configuration parameter, which checks the number and the value for the size and asks for confirmation before it writes. While the write waits for a sleeping device, the tab says so. Closing the dialog cancels the write.
- **Link**: the link diagnostics of the device and a **Read Link Diagnostics** button, which confirms a read, says "Nothing was read" when the stick provides neither routes nor neighbors, and shows its error when the read fails. While the stick is not connected, the tab says that it shows the last known values. Without link diagnostics, or before the stick connected, the tab says so.

A request to a sleeping device waits for its next wake-up, at most 10 minutes, and then fails. A request to a dead device is still sent, so that a device that was powered again can be reached; when it fails, the error says that the device is presumed dead.

### Link Diagnostics

While the hub option `ReadLinkDiagnostics` is on, each device has a `Link` subject that shows how well the stick reaches the device. It is null when the option is off. Values that are not known are listed under "No value" in the subject browser and show as "-" in the edit dialog.

| Property | Description |
|----------|-------------|
| `Route` | The relays of the route by name, such as "via Hallway Plug (3), Node 7 (hidden)", or "Direct" without relay; a relay that is not in the network is shown as "not in network" |
| `RepeaterNodeIds`, `RouteSpeed` | The node IDs of the relays and the speed of the route |
| `FailedHop` | The hop at which the last transmission with a transmit report failed by name, such as "between Hallway Plug (3) and Node 7 (hidden)"; only on sticks with transmit reports |
| `Neighbors`, `NeighborNodeIds` | The nodes that the device reaches directly by name, or "None", as the stick recorded them when the device was added or at the last network rebuild by another tool; they do not follow a move |
| `LastReadTime` | When the route or the neighbors were last read |
| `TransmitCount`, `TransmitFailureCount` | The acknowledged transmission attempts, and the attempts that failed. A command that was acknowledged at the third attempt counts 2 failures and 1 transmission |
| `CommandFailureCount` | The commands and pings that failed after all attempts; a command that the stick did not accept or did not report back on is not counted, nor are answers to the device's Supervision requests and the message that sends a device back to sleep |
| `ResponseTimeoutCount` | The acknowledged Get requests that got no report in time. A Get that is never acknowledged counts as transmit failures and a command failure instead |
| `ReceivedCount`, `ReceiveErrorCount` | The commands that were received from the device, and those received with an error |
| `LastTransmitStatus`, `LastTransmitStatusText` | The result of the last transmission, and as text, such as "Acknowledged" or "No acknowledgment" |
| `SignalStrength`, `SignalStrengthText` | The signal strength in dBm and as text, averaged over recent transmissions. "Receiver saturated" and "No signal detected" are shown as text only, never as dBm |

The device widget shows the route, **Failed transmissions** as "failed of all attempts", such as "2 of 40", once there are some, and the signal strength when known. The **Link** tab of the device's edit dialog shows every value.

**When the values are read.** The route and the neighbors are read from the stick's memory, never from the device, so nothing is sent over the radio and a sleeping device is not woken up. They are read when the hub connects, for a device that is added while the hub is connected, after a command or a ping with a failed attempt that was counted as a transmit failure (unless the stick's transmit report of that attempt gave the route), and by the **Read Link Diagnostics** operations of the hub and the device. A failed answer to a Supervision request and a failed Wake Up No More Information count as transmit failures but read no route. A missed acknowledgment of a device that is presumed asleep is not counted and reads nothing, and neither does a command that the stick did not accept or did not report back on. There is no timer, so the values can be stale between reads. After moving a device, first send it a command, for example with **Refresh**, so that the stick finds and stores its new route, then run **Read Link Diagnostics**. On sticks with transmit reports, the route also changes with each transmission, while `LastReadTime` only moves when the stick's memory is read.

**The counts** are totals since HomeBlaze started, only while link diagnostics are read. They are kept when the stick reconnects, but not saved, so they start at 0 after a restart. They also start at 0 when a device is hidden and shown again, when the stick of another network was connected in between, and when `ReadLinkDiagnostics` is turned off and on again. For commands and pings, a missed acknowledgment of a device that can sleep is not counted when the device is presumed asleep, that is, any missed acknowledgment it did not follow with a frame. Wake Up No More Information, the message that sends the device back to sleep, is the exception: its missed acknowledgment counts as a transmit failure. The answer to a Supervision request of the device has no such rule: its missed acknowledgment is not counted only when the device is already marked asleep. The history records the four failure counts (transmit failures, command failures, response timeouts and receive errors) and the route; the other values are not recorded. The recorded route holds the names of the relays, so renaming or hiding a relay writes a new row.

**The signal strength** is known only on sticks that list the Serial API function SerialApiSetup and send transmit reports, typically 700 and 800 series sticks. It is the strength of the acknowledgment as the stick received it, so for a device reached through relays it is the signal from the last relay, not from the device. A 500 series stick such as the Aeotec Z-Stick Gen5 shows routes, neighbors and counts, but no signal strength, and its route is the last working route that the stick stored, not the route of each transmission. If a stick does not list a function, or lists one that it does not support, that value stays empty and the log says so once per connection. A read that the stick does not answer within 1 s after acknowledging it, or rejects on every attempt, counts as not supported.

### Removed Devices

The hub removes the device of a node that is hidden or left the network, and every device when the stick belongs to another network. This only happens while the hub reconnects. A removed device can no longer be used, as its node ID may name another node now: its requests, also those of its components, and saving its name or hidden flag fail with an error such as "Device 20 is no longer part of the hub.", and nothing is sent. An edit dialog that is still open for it disables **Set**; close it and open the dialog of the device that has the node ID now.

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

`IPowerMeter`, from electric Meter reports. `MeasuredPower` in W is the last import power minus the last export power, where a power report other than 0 in one direction sets the other direction to 0, so a meter that reports only the active direction shows no stale value of the other. `TotalImportedEnergy` and `TotalExportedEnergy` are in Wh. Other meter types and scales, such as voltage, current or gas, go to `Values`.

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
| Key Released | `LongRelease`, then `None` | 1 |

A held key without a further Key Held Down within 400 ms (60 seconds when the device uses Slow Refresh) ends with `LongRelease` and `PressCount` 1, so a lost release does not leave the button held. A press while a hold is open first ends the hold. A notification with the same sequence number as the last one is a retransmission and is dropped. `ButtonEvent.DeviceId` is `zwave/{nodeId}/buttons/{scene}`.

### Generic Notifications and Values

A notification also updates the entry of its type in `Notifications` (`ZWaveNotification` with `NotificationType`, `Event`, `EventLabel` and `Status`), when the entry exists or its report is allowed to create it. This includes the version 1 alarms and the Sensor Alarm types without a component. The key is `"{endpoint}-{Type}"`, such as `"0-AccessControl"`, `"0-Alarm{type}"` for a version 1 alarm and `"0-SensorAlarm{type}"`.

Readings without a contract go to `Values` (`ZWaveValue` with `Label`, `Value`, `Text` and `Unit`). A Multilevel Sensor entry is named after its sensor type, such as `"0-Voltage"` (an unknown type is `"0-Type{n}"`), a meter entry after the meter type and quantity, such as `"0-ElectricVoltage"`, and a Binary Sensor entry `"0-Binary{Type}"` with the value 1 or 0. These entries show the Sensors icon.

### Values of Other Command Classes

Every other report that carries readings, such as Thermostat Setpoint, Thermostat Mode or Protection, adds an entry with the Tune icon to `Values` for each of its values except its keys, the fields that tell instances apart. The refresh reads the reports whose Get needs no parameter and each supported thermostat setpoint, humidity setpoint and color component; any other value appears once the device reports it. The device's own reports keep the values current. An entry is named `"{endpoint}-{name}"`, where the name joins these parts with `-`:

- the report's id, its type name in the Z-Wave library without "Report", such as `ThermostatSetpoint` or `SwitchColor`,
- the id of the named value of each key, such as the setpoint type `Heating1` or the color component `Red`, or its number when the value has no name,
- the field's id, such as `Value` or `CurrentValue`,
- `Scale{n}` for a decimal with a scale, so that °C and °F never share an entry.

For example `"0-ThermostatSetpoint-Heating1-Value-Scale0"` holds 21.5 in °C, `"0-ThermostatMode-Mode"` holds 1 with the text `Heat`, `"0-SwitchColor-Red-CurrentValue"` the level of red, and `"0-HumidityControlSetpoint-Humidifier-Value-Scale0"` the humidifier setpoint in %. The ids are names of the Z-Wave library's types and members, which change only with a breaking change of the library. `Label`, also the title, joins the labels of the Z-Wave definitions: the report's, the label or number of each key's value, the field's when the report has more than one value, and for a decimal with a scale its unit in parentheses, or `scale {n}` when the unit is unknown, such as `Thermostat Setpoint Heating 1 (°C)` or `Color Switch Red Current Value`. `Value` is the number, 1 or 0 for a flag, `Text` the label of a named value, and `Unit` the unit of a decimal. The subject browser shows the entries as children of the device, with their history; the device widget does not.

An entry appears with the first report after the interview of the device is complete, and stays when the device is interviewed again or the stick reconnects. Readings that the Z-Wave library leaves out of its generic values, such as those of configuration, schedules or tariffs, get no entry.

## Interview and Node Cache

The hub interviews each device once: its protocol information, manufacturer, versions, command classes, endpoints and what each command class supports. These static facts are kept in `ZWave/NodeCache/` of the data folder, keyed by home ID, so that after a restart the hub only reads the current values. Readings are not cached and are null until the device reports or the refresh reads them. Components are created when the interview of a device is complete; capabilities whose supported values the device cannot report (older command class versions) get their component from the first report, also from one that only clears an alarm. The exception is an idle notification for the whole Home Security type: it does not say whether the device detects motion or tampering, so it clears the presence and tamper components that exist and creates none.

After an update of HomeBlaze, devices keep their components and are not interviewed again, and the thermostat setpoint types, humidity setpoint types or color components that their saved data lacks are read at the next refresh, such as the one after the hub connects.

A sleeping device is interviewed and refreshed when it wakes up, which can take hours for some devices; press its button to wake it up sooner. The interview of a device that does not answer is given up after five attempts and shows as given up; the next connect or **Interview Again** starts it again.

## Wake-Up Destination and Lifeline

These are the only writes the interview makes to a device:

- **Wake-up destination** (`SetWakeUpDestination`): a sleeping device sends its wake-up notification only to its wake-up destination. Without the controller as the destination, the hub never learns when the device is awake, so it cannot interview or refresh it.
- **Lifeline** (`ConfigureLifeline`): the lifeline is association group 1, the devices a device sends its reports to. A device whose lifeline misses the controller sends no updates on its own, and the hub only learns a value when it reads it. The interview changes the lifeline only on Z-Wave Plus devices, as an older device may use group 1 to control other devices.

Both are on by default, as most devices need them to work with a new controller. They apply to every device of the hub; turn them off when another controller manages the devices and their settings should stay as they are. A device whose lifeline misses the controller shows a warning in its widget and its edit dialog, see [A device never updates on its own](#a-device-never-updates-on-its-own).

## Known Limitations

These features are not supported yet and may follow later:

- **Replacing a failed device** with a new one that takes over its node ID. Add the new device on its own instead. It gets its own node ID, so set its name again and update what points to the old device, such as pages and automations.
- **Rebuilding routes** (healing the network), for example after devices were moved. The hub sends its commands with automatic routing, so the stick tries other routes when it cannot reach a device on the known one.
- **S0 and S2 encryption**, see [Supported Devices](#supported-devices).
- **Link diagnostics:** no signal strength and only the stored route on sticks without transmit reports, values can be stale between reads, and counts are not saved, see [Link Diagnostics](#link-diagnostics).
- **Failure counts of battery devices:** a missed acknowledgment while such a device is awake is taken as the device going to sleep, so its failure counts mostly show Wake Up No More Information. Use `ResponseTimeoutCount` and the route for it, see [Link Diagnostics](#link-diagnostics).
- **Values of other command classes are read only.** Setting them needs typed support.
- **Labels of these values** come from the Z-Wave definitions and can read technically, such as `Local Protection State`.

Adding and removing devices also has these limits:

- **Reused numbers:** pages and automations use the number of a device. If the stick gives it to another device, those for the old device show or control the new one, even though the hub deleted the saved data. Update or remove them before you add another device.
- **A device that was added another way**, for example with the stick's button, can get the old name, hidden setting or interview data of a reused number.
- **A crash or a failed save at the wrong moment** can leave the old data for a new device. For example, device 24 was removed with another program, a new device gets number 24, and HomeBlaze stops before the deletion is saved. Rename the device, show it in the hub's edit dialog or run **Interview Again**.
- **Adding a device that is already in the network** changes nothing. The stick reports its existing number, and HomeBlaze says so. If the stick ever gave a different device a number that is still on its own list, HomeBlaze would treat it as the old one.
- **Changes made outside HomeBlaze** while it is connected block adding and removing until **Reconnect**.
- **While a failed device is being removed,** other commands can wait for up to 125 seconds.
- **If the interview data can't be saved,** old data for a reused number can also come back after a reconnect. **Interview Again** fixes it.
- **If the stick doesn't report a new device's number,** the result of adding is unclear, and nothing is deleted. After the reconnect, the device can get the old name, hidden setting or interview data that was saved for its number. This can also happen if the connection ends exactly while a number is being assigned. Rename the device, show it in the hub's edit dialog or run **Interview Again**.
- **After an unclear removal of a failed device,** adding and removing are blocked for about 2 minutes, as the stick may still be removing it. A restart of HomeBlaze forgets this, so then wait 2 minutes yourself before you add a device.
- **Other controllers** are not supported. If one was added by mistake, remove it again.
- **The stick's list of failed devices has only 5 entries,** so a device that isn't on it may still be dead. **Remove Failed Device** pings the device first, which can put it on the list.
- **A removed failed device** must be reset before it is used again.
- **The stick decides** whether a failed device can be removed. It is not known whether it puts sleeping devices on its list of failed devices. If it doesn't, they probably can't be removed this way.

## Troubleshooting

### The hub cannot open the serial port

On Linux the user that runs HomeBlaze needs access to the port, usually through the `dialout` group: `sudo usermod -aG dialout <user>`, then log in again. In Docker, uncomment the lines of the compose file for USB serial sticks, see [Installation](../administration/installation.md#hardware-and-discovery); `Operation not permitted` then means that the major number of the port is missing from `device_cgroup_rules`, and `Permission denied` on an SELinux host means the label. Another program that holds the port, such as another Z-Wave controller software, also blocks it.

### The port changed after replugging

`/dev/ttyACM0` can become `/dev/ttyACM1` when the stick is plugged in again. Use the `/dev/serial/by-id/...` path, which **Ports found** lists instead.

### A device never updates on its own

Check `IsLifelineMissing`. When it is true, turn on the lifeline option of the hub, then run **Interview Again** in the pane of the device in the subject browser. This works only for a Z-Wave Plus device: the hub leaves group 1 of an older device unchanged. A sleeping device only sends updates when it wakes up or detects something.

### A device stays at an interview stage

A sleeping device continues its interview when it wakes up; wake it up with its button, as its manual describes. A device that is out of range or without power shows Dead; bring it back and use **Interview Again**.

### A device is unreliable

Open the **Link** tab of the device. Compare **failed attempts** with **Acknowledged**: many failed attempts mean the stick often does not reach the device. Check **Route** for a relay that is unplugged, far away, hidden or "not in network", and check **Neighbors**: a device with few or no neighbors is hard to reach. For a battery device, look at **response timeouts** and **Route** instead, as its failed attempts mostly show the message that sends it back to sleep, see [Known Limitations](#known-limitations). After you moved a device, send it a command first, for example with **Refresh**, then run **Read Link Diagnostics** to see its new route; its neighbors do not follow a move. Rebuilding routes is not supported yet, see [Known Limitations](#known-limitations).

### The hub says the stick belongs to another network

See [Home ID](#home-id).

## Implementation Details

- The hub uses the Z-Wave SDK `Namotion.ZWave`, which implements the Serial API, the interview, the node cache and the command classes.
- After a connection failure the hub connects again after 3 seconds, doubling up to 5 minutes, and resets the delay after a successful connect. A configuration change that needs a new connection and the reconnect after an operation connect at once.
- Some time limits for adding and removing devices, such as the 60 seconds the stick waits for a device, were checked against the programming guide of 500 series sticks (INS13954). The others are not in the guide, such as the 125 seconds for removing a failed device and the waits for the stick to confirm a STOP; they follow other programs or are our own choice.
- The device and component subjects are kept across reconnects to the same network and bound to the new connection, so pages, automations and history keep pointing at the same subjects. A stick with another home ID replaces every device and component.
- The SDK raises its events one at a time on its dispatch loop, and all components change there, except the timed reset of the tamper sensor and of a held button, which guard their own state.
