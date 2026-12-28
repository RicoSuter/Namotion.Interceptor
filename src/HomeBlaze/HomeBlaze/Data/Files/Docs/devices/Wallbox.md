---
title: Wallbox EV Charger
icon: EvStation
---

# Wallbox EV Charger

The Wallbox integration supports Pulsar MAX, Pulsar Plus, Commander 2, Quasar, and other Wallbox EV chargers via the Wallbox cloud API.

## Configuration

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Name` | string | "" | Display name |
| `Email` | string | "" | Wallbox cloud account email |
| `Password` | string | "" | Account password (stored encrypted) |
| `SerialNumber` | string | "" | Charger serial number; fixed once the first request of the charger starts, and can be set in the edit dialog while it is empty (see [Serial number change](#serial-number-change)) |
| `PollingInterval` | TimeSpan | 90 seconds | API polling interval (min 60s recommended) |
| `RetryInterval` | TimeSpan | 60 seconds | Wait after a failed connection or status read before the next attempt; a change of the configuration ends the wait |

## Operations

| Operation | Description |
|-----------|-------------|
| `Pause Charging` | Pause the current charging session |
| `Resume Charging` | Resume a paused charging session |
| `Lock` | Lock the charger |
| `Unlock` | Unlock the charger (requires confirmation) |
| `Set Charging Current Limit` | Set the most current that the vehicle may draw, in whole amperes from 6 A up to the hardware maximum (32 A while it is unknown) |
| `Set Energy Price` | Set energy price per kWh |
| `Set ICP Max Current` | Set grid maximum current (requires administration and confirmation) |
| `Set Eco-Smart Mode` | Set solar charging mode (Disabled, Eco, Full Solar) |
| `Reboot` | Reboot the charger (requires administration and confirmation) |
| `Update Firmware` | Trigger firmware update (requires administration and confirmation) |
| `Toggle/Lock/Unlock Charge Port` | Control the vehicle charge port lock; toggle and unlock require confirmation |

Operations that require administration run only for a full administrator, see [Administration](../administration/authorization.md#administration), as they change the house installation or the charger itself. Operations that require confirmation cannot be called through MCP, neither by [AI agents](../administration/ai-agents.md#tools-and-permissions) nor by external clients. The charger has no charge port lock API: the Type 2 connector latch releases whenever a session is paused, so `Pause Charging`, which needs no confirmation, also releases it while the car is charging.

Every operation that sends a command follows these rules:

- **Failures**: The operation fails with an error before the integration has set up its access to the cloud, which happens at the start and again after a change of the configuration, and after the integration has stopped. It also fails before the first status of the charger is shown, and after a status could not be applied until the next one is. The charge port operations (`Toggle/Lock/Unlock Charge Port`) fail in these cases too, also when they would send nothing. It also fails when the command cannot be sent or the Wallbox cloud does not confirm it, for example while the cloud is unreachable. A command that was not confirmed may still take effect. While the integration runs with a complete configuration, commands are also sent while `IsConnected` is false, because it stays false until the next successful status read, also when the cloud is reachable again.
- **Status afterwards**: The status of the charger is read after every command. Once the cloud has accepted the command, a failing status read afterwards does not fail the operation. The operation normally returns before that status is shown, so decide from the state properties, such as `IsPaused` and `IsPluggedIn`, and not from the completion of the operation.
- **Cancellation**: When the caller cancels, the operation fails with a cancellation, also when the cloud has already accepted the command and only the status read afterwards is canceled.
- **Order**: Commands and status reads run one after the other, so a command waits for a running status read. The statuses are shown in the order they were requested, so a status that was requested before a command is never shown after the status of the command. The read of the charging sessions does not hold a command back.
- **Change observers**: A change observer may call an operation and even wait for it synchronously, but must not wait for a state property to change: other changes of the state can be applied only after the observer has returned.
- **Duration**: Each request to the cloud ends after 20 seconds, but a command can need several: waiting for a running status read, renewing the sign-in, a retry after a rejected token, and the status read afterwards.

Setting the limit does not resume a paused session. The limit is kept in the configuration of the charger, so it also applies to the next session. Pausing a paused charger or one without a vehicle, and resuming one that charges, are sent to the cloud like any other command. They were not tested against a real charger, so whether the cloud accepts them without effect or refuses them is not known.

## Serial number change

A charger sends every request to the cloud with the serial number of its first request, so the number is fixed once that request starts, also if the request fails, for example at the sign-in: setting another number then fails with an error, and the charger keeps its number and its values and takes commands as before. To use another charger, add it as a new charger. The edit dialog shows the number read-only, unless it is empty: a charger without a serial number sends no request, so its number can be set there.

A number that is set before the first request, such as when the charger is loaded or set up, is taken as it is. Setting the same number again changes nothing. When the serial number in the configuration file is edited by hand, the charger is created again with the new number, as after a restart, so the former instance never shows values of another charger.

## State Properties

| Property | Unit | Description |
|----------|------|-------------|
| `IsConnected` | - | Cloud API connection status; false after the integration has stopped and while its configuration is missing; the last values stay visible, except that each change of the configuration clears `TotalConsumedEnergy` until the sessions are read again after the next poll |
| `Status`, `StatusMessage` | - | Service status and its message, such as the error of a failed status read or "Charger is offline"; after a failed status read, a status read after a command sets `Status` from `Error` back to `Running` together with its message |
| `LastUpdated` | - | When the status was requested that the other values come from |
| `ChargerStatus` | - | Detailed charger status (Ready, Charging, Paused, etc.) |
| `IsPluggedIn` | - | True while a vehicle is connected according to the status, false for Ready and for Locked without a vehicle, null while the status does not tell (error, update, offline, unknown status) |
| `IsCharging` | - | Whether actively charging |
| `IsPaused` | - | Whether charging is paused, null when unknown, for example while the charger is locked or offline, or the cloud cannot be reached |
| `ControlStatus` | - | Whether the charger follows commands: `Available`, `SelfControlled` (Eco-Smart or a schedule), `Locked`, `Updating` or `Error`, the last of these that applies; null when unknown, also while the cloud cannot be reached |
| `IsWaitingForPower` | - | True while the vehicle waits in the queue of power sharing or power boost, where the installation leaves no power for the charger; false for the other statuses, also while the charger withholds power itself because it is paused, locked, scheduled or waits in the queue of Eco-Smart, which `IsPaused` and `ControlStatus` report; null when unknown, also while the cloud cannot be reached |
| `ChargingPower` | Watt | Current charging power |
| `ChargingCurrent` | Ampere | Actual charging current, estimated from the power and the phases of the installation, so a third too low for a vehicle that charges on one phase at a three-phase charger |
| `MinimumChargingCurrentLimit` | Ampere | Lowest limit that `Set Charging Current Limit` accepts, the lowest current that the charger can offer a vehicle, always 6 A |
| `MaximumChargingCurrentLimit` | Ampere | Highest limit that `Set Charging Current Limit` accepts, the highest current that the installation and the charger allow; null while the charger does not report it, and the limit can then be set up to 32 A |
| `ChargingCurrentLimit` | Ampere | Limit that is set at the charger, the most current that the vehicle may draw; power sharing, Eco-Smart or the ICP limit can offer less |
| `MaximumChargingPower` | Watt | Hardware maximum power (current × 230 V × phases of the installation) |
| `ChargingPhases` | - | Always null: the cloud reports the phases of the installation, not those that the vehicle charges on |
| `ChargeLevel` | Percent | Vehicle battery level (when car reports SoC) |
| `IsLocked` | - | Charger lock state |
| `TotalConsumedEnergy` | WattHour | Lifetime energy of all charging sessions (finished sessions refreshed every 30 minutes, plus the current session until the cloud ends it); null until the sessions were read |
| `EnergyPrice` | Currency/kWh | Configured energy price |
| `IsEcoSmartEnabled` | - | Whether Eco-Smart is enabled |
| `EcoSmartMode` | - | Current Eco-Smart mode |
| `SoftwareVersion` | - | Charger firmware version |
| `AvailableSoftwareUpdate` | - | Available firmware update |
| `Model` | - | Charger model name |
| `ProductCode` | - | Part number / SKU |
| `Session` | - | Current charging session (see below) |

### Session

The `Session` child subject describes the current charging session.

| Property | Unit | Description |
|----------|------|-------------|
| `IsCharging` | - | Whether the session is charging |
| `AddedEnergy` | WattHour | Energy added in the session |
| `AddedGreenEnergy` | WattHour | Solar energy added in the session |
| `AddedGridEnergy` | WattHour | Grid energy added in the session |
| `AddedRange` | km | Range added in the session |
| `ChargingTime` | TimeSpan | Session duration |
| `SessionCost` | Currency | Session cost |
| `ChargeLevel` | Percent | Vehicle battery level (when the car reports it) |

## Interfaces

- `IVehicleCharger` - EV charger state with the charging phases, and control (pause/resume)
- `IVehicleChargerCurrentLimitState` - The limit of the charging current and the range in which it can be set
- `IVehicleChargerCurrentLimitController` - Sets the limit of the charging current
- `IPowerSensor` - Power and energy consumption
- `IConnectionState` - Cloud connectivity
- `ISoftwareState` - Firmware version tracking
- `IDeviceInfo` - Hardware identity (manufacturer, model, serial, product code)
- `IMonitoredService` - Service lifecycle status

## JSON Configuration Example

```json
{
  "$type": "Namotion.Devices.Wallbox.WallboxCharger",
  "name": "Garage Charger",
  "email": "user@example.com",
  "password": "secret",
  "serialNumber": "910037",
  "pollingInterval": "00:01:30",
  "retryInterval": "00:01:00"
}
```

## Cloud API

The integration uses two Wallbox cloud API hosts: `user-api.wall-box.com` for authentication and `api.wall-box.com` for data/control. The API has rate limiting, so polling intervals below 60 seconds are not recommended.

| Endpoint | Host | Purpose |
|----------|------|---------|
| `GET /users/signin` | user-api | Authentication (Basic → JWT) |
| `GET /users/refresh-token` | user-api | Token refresh (Bearer) |
| `GET /v3/chargers/groups` | api | List chargers for account |
| `GET /chargers/status/{id}` | api | Charger status and configuration |
| `PUT /v2/charger/{id}` | api | Lock/unlock, set current |
| `POST /chargers/config/{id}` | api | Set energy price, ICP max current |
| `POST /v3/chargers/{id}/remote-action` | api | Pause, resume, reboot, firmware update |
| `PUT /v4/chargers/{id}/eco-smart` | api | Solar charging mode |
| `GET /v4/groups/{id}/charger-charging-sessions` | api | Historical sessions |
