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
| `SerialNumber` | string | "" | Charger serial number |
| `PollingInterval` | TimeSpan | 90 seconds | API polling interval (min 60s recommended) |
| `RetryInterval` | TimeSpan | 60 seconds | Delay after connection error |

## Operations

| Operation | Description |
|-----------|-------------|
| `Pause Charging` | Pause the current charging session |
| `Resume Charging` | Resume a paused charging session |
| `Lock` | Lock the charger |
| `Unlock` | Unlock the charger (requires confirmation) |
| `Set Maximum Charging Current` | Set maximum charging current (6-32A) |
| `Set Energy Price` | Set energy price per kWh |
| `Set ICP Max Current` | Set grid maximum current (requires administration and confirmation) |
| `Set Eco-Smart Mode` | Set solar charging mode (Disabled, Eco, Full Solar) |
| `Reboot` | Reboot the charger (requires administration and confirmation) |
| `Update Firmware` | Trigger firmware update (requires administration and confirmation) |
| `Toggle/Lock/Unlock Charge Port` | Control the vehicle charge port lock; toggle and unlock require confirmation |

Operations that require administration run only for a full administrator, see [Administration](../administration/authorization.md#administration), as they change the house installation or the charger itself. Operations that require confirmation cannot be called through MCP, neither by [AI agents](../administration/ai-agents.md#tools-and-permissions) nor by external clients. The charger has no charge port lock API: the Type 2 connector latch releases whenever a session is paused, so `Pause Charging`, which needs no confirmation, also releases it while the car is charging.

## State Properties

| Property | Unit | Description |
|----------|------|-------------|
| `IsConnected` | - | Cloud API connection status |
| `ChargerStatus` | - | Detailed charger status (Ready, Charging, Paused, etc.) |
| `IsPluggedIn` | - | Whether a vehicle is plugged in |
| `IsCharging` | - | Whether actively charging |
| `ChargingPower` | Watt | Current charging power |
| `ChargingCurrent` | Ampere | Actual charging current (estimated from power/phases) |
| `MaximumAvailableChargingCurrent` | Ampere | Hardware max current |
| `MaximumChargingCurrent` | Ampere | Configured max current |
| `MaximumChargingPower` | Watt | Hardware max power (current × 230V × phases) |
| `ChargeLevel` | Percent | Vehicle battery level (when car reports SoC) |
| `IsLocked` | - | Charger lock state |
| `TotalConsumedEnergy` | WattHour | Lifetime energy of all charging sessions (finished sessions refreshed every 30 minutes, plus the current session); null until the sessions were read |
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

- `IVehicleCharger` - EV charger state and control (pause/resume)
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

The integration uses two Wallbox cloud API hosts: `user-api.wall-box.com` for authentication and `api.wall-box.com` for data/control. The API has rate limiting -- polling intervals below 60 seconds are not recommended.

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
