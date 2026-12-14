---
title: NUT
icon: BatteryChargingFull
---

# NUT

Reads the uninterruptible power supplies (UPS) of a Network UPS Tools (NUT) server. One `NutServer` connects to the `upsd` daemon over TCP, polls every UPS it monitors and shows each one as a `NutUps` child with its battery level, remaining runtime, power, load, voltages and status (online, on battery, battery low, replace battery, overload). Everything is read only: HomeBlaze sends no commands, no `SET` requests and no shutdown signals, and it does not act as an `upsmon` client.

## Setup of upsd

NUT must run on a host that is wired to the UPS, such as a Raspberry Pi or a server with a USB cable to the UPS. A UPS that is connected over USB uses the `usbhid-ups` driver, which reads the UPS and hands the values to `upsd`.

1. Install NUT on that host, for example with `apt install nut`.
2. Define the UPS in `ups.conf`:

   ```ini
   [ups]
       driver = usbhid-ups
       port = auto
       desc = "UPS"
   ```

3. Make `upsd` reachable from HomeBlaze in `upsd.conf`. By default it listens on the loopback address only. Use `LISTEN 0.0.0.0 3493` to listen on all interfaces, or the address of the host on the network or container network that HomeBlaze uses.
4. Reading needs no login on most servers. To require one, add a monitor user to `upsd.users`:

   ```ini
   [monitor]
       password = a-long-random-password
       upsmon secondary
   ```

5. Start the services (`nut-driver`, `nut-server`) and check with `upsc ups@localhost` on the host that the values appear.

NUT has no encryption: HomeBlaze does not use STARTTLS, so a password travels in plain text and anyone on the network path can read the UPS values. Restrict access to port 3493 with a firewall so that only HomeBlaze can reach it, and use a password that you use nowhere else.

## Configuration

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Name` | string | "NUT Server" | Display name |
| `HostAddress` | string | null | Host name or IP address of `upsd`, without a port. Empty leaves the subject idle |
| `Port` | int | 3493 | TCP port of `upsd` |
| `Username` | string | null | User of `upsd.users`, optional |
| `Password` | string (secret) | null | Password of the user, optional |
| `PollingInterval` | TimeSpan | 10 seconds | How often to read the UPS |
| `RetryInterval` | TimeSpan | 30 seconds | Delay after a connection error |

HomeBlaze logs in only when both `Username` and `Password` are set. Both intervals are limited to 1 second through 3600 seconds; zero or a negative value uses the default. A connection that cannot be established, or a request that `upsd` does not answer, fails after 10 seconds, so the server is shown as an error and reconnected after the retry interval or when the settings are saved.

In the settings in HomeBlaze, the stored password is never shown again. Leave the field empty to keep it. It is kept only while the host address and the port stay the same; when either changes, saving removes it and you enter it again, so it is never sent to another server.

## State Properties of NutServer

| Property | Description |
|----------|-------------|
| `IsConnected` | Connection status |
| `Status` | Service status |
| `StatusMessage` | Reason for an error or for the idle state |
| `LastUpdated` | Time of the last successful poll |
| `Devices` | The UPS of the server, keyed by their NUT name |

## State Properties of NutUps

| Property | Unit | Description |
|----------|------|-------------|
| `BatteryLevel` | fraction 0 to 1 | Battery charge (`battery.charge`) |
| `RemainingBatteryRuntime` | TimeSpan | Estimated runtime on battery (`battery.runtime`) |
| `IsRunningOnBattery` | - | The UPS runs on battery (`OB`) |
| `IsBatteryLow` | - | The battery is low (`LB`) |
| `IsBatteryReplacementNeeded` | - | The battery needs replacing (`RB`) |
| `IsOnline` | - | The UPS runs on mains power (`OL`) |
| `IsOverloaded` | - | The UPS is overloaded (`OVER`) |
| `Power` | Watt | Real power of the load (`ups.realpower`) |
| `Load` | fraction 0 to 1 | Load (`ups.load`) |
| `ApparentPower` | VoltAmpere | Apparent power (`ups.power`) |
| `NominalPower` | Watt | Rated real power (`ups.realpower.nominal`) |
| `NominalApparentPower` | VoltAmpere | Rated apparent power (`ups.power.nominal`) |
| `InputVoltage` | Volt | Input voltage (`input.voltage`) |
| `OutputVoltage` | Volt | Output voltage (`output.voltage`) |
| `BatteryVoltage` | Volt | Battery voltage (`battery.voltage`) |
| `StatusFlags` | - | The raw status tokens (`ups.status`) |
| `Alarm` | - | Alarm text (`ups.alarm`) |
| `Manufacturer`, `Model`, `SerialNumber`, `SoftwareVersion`, `Description` | - | Identity of the UPS |
| `IsConnected` | - | Whether the readings are current |
| `LastUpdated` | - | Time of the last successful poll |

A value that the driver does not report, or that cannot be parsed, is empty. When `upsd` reports a UPS as stale (`DATA-STALE`, `DRIVER-NOT-CONNECTED`) or `ups.status` is missing, every live reading of that UPS is empty and `IsConnected` is false, while the identity keeps its last value. `TotalConsumedEnergy` is always empty, because a UPS has no energy counter.

## CyberPower Notes

- A CyberPower UPS on `usbhid-ups` reports `ups.realpower` (the `Power` property in watts) only with NUT 2.8.3 or newer. Debian 12 ships NUT 2.8.0 and Debian 13 ships 2.8.1, so a newer build or a backport may be needed. Without it, `Power` stays empty.
- The watts come in steps of about 1 % of the nominal power, so a small load shows as a coarse value.
- There is no energy counter, so `TotalConsumedEnergy` stays empty.

## Interfaces

NutUps implements:

- `IUninterruptiblePowerSupply` - battery level, runtime and status
- `IPowerSensor` - measured power
- `IDeviceInfo` - manufacturer, model and serial number
- `ISoftwareState` - firmware version
- `IConnectionState` - whether the readings are current

NutServer implements:

- `IMonitoredService` - service status
- `IConnectionState` - connection tracking
- `INetworkHost` - configured host address
- `IHubDevice` - the UPS are its children

## Limits

HomeBlaze only reads. Instant commands (such as a battery test or beeper control), `SET` of variables and the shutdown handling of `upsmon` are not supported; use NUT's own tools for those.

## JSON Configuration Example

```json
{
  "$type": "Namotion.Devices.Nut.NutServer",
  "name": "UPS Server",
  "hostAddress": "192.0.2.10",
  "port": 3493,
  "pollingInterval": "00:00:10",
  "retryInterval": "00:00:30"
}
```
