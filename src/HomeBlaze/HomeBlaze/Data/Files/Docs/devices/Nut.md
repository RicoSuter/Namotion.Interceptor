---
title: NUT
icon: BatteryChargingFull
---

# NUT

Reads the uninterruptible power supplies (UPS) of a Network UPS Tools (NUT) server. One `NutServer` connects to the `upsd` daemon over TCP, polls every UPS it monitors and shows each one as a `NutUps` child with its battery level, remaining runtime, power, load, voltages and status (online, on battery, battery low, replace battery, overload). Everything is read only: HomeBlaze sends no commands, no `SET` requests and no shutdown signals, and it does not act as an `upsmon` client.

## Supported Devices

- Any UPS that a NUT driver supports, see the [NUT hardware compatibility list](https://networkupstools.org/stable-hcl.html).
- Tested against a simulated `upsd`; not yet verified on real hardware. A "Verified on" line is added here once it is.
- Model specific behavior is described in [Device Notes](#device-notes).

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
4. Start the services (`nut-driver`, `nut-server`) and check with `upsc ups@localhost` on the host that the values appear. On Debian and Ubuntu packages, set `MODE=netserver` in `/etc/nut/nut.conf`, or `nut-server` does not start.

`upsd` has no authentication for reads, so HomeBlaze needs no entry in `upsd.users` and sends no user name or password. Access is controlled only by the `LISTEN` address in `upsd.conf` and by a firewall: restrict port 3493 so that only HomeBlaze can reach it. The protocol is unencrypted, so anyone on the network path can read the UPS values.

The values are not authenticated either. Anyone who can answer on the network path, or pose as the `upsd` host, can forge them, for example report "on battery" or "battery low". When automations act on these values, use the [Docker Compose setup](#setup-with-docker-compose) or a dedicated network segment between HomeBlaze and `upsd`. HomeBlaze bounds what it accepts from the server (the number of UPS and variables, the size of a reply and the length of text values), but it cannot tell a forged value from a real one.

## Setup with Docker Compose

When HomeBlaze runs in Docker Compose on the host that is wired to the UPS, run NUT as a second service in the same compose file. HomeBlaze then reaches `upsd` by its service name over the internal compose network, and port 3493 is never published to the network, which avoids the missing authentication and encryption entirely.

```yaml
services:
  homeblaze:
    # ... existing HomeBlaze service
    depends_on:
      - nut

  nut:
    # A NUT image with upsd and usbhid-ups, 2.8.3 or newer, pinned to a version tag or a digest.
    image: <nut image>@sha256:<digest>
    restart: unless-stopped
    # Allows USB character devices only (major 189); the bus itself is mounted read only.
    device_cgroup_rules:
      - "c 189:* rwm"
    volumes:
      - /dev/bus/usb:/dev/bus/usb:ro
      - ./nut:/etc/nut
    # No "ports:" section: upsd is reachable only inside the compose network.
```

The `./nut` folder holds the configuration files:

- `nut.conf`: `MODE=netserver`
- `ups.conf`: the UPS section as above, with `driver = usbhid-ups` and `port = auto`
- `upsd.conf`: `LISTEN 0.0.0.0 3493`, which only means every address of the container itself

In HomeBlaze, set `HostAddress` to the service name (`nut`) and `Port` to 3493.

Things to check:

- Passing a USB device into a container works with Docker on Linux. Docker Desktop on macOS or Windows cannot pass the UPS through; run NUT directly on the host there instead.
- Do not map the whole `/dev/bus/usb` with `devices:`, and do not run the container privileged. The cgroup rule above allows USB devices only, and the read only mount keeps the container from creating device nodes. Mapping a single symlink such as `/dev/ups` does not work with `usbhid-ups`, because the driver looks for the UPS under `/dev/bus/usb` by vendor and product ID. The rule still allows every USB device on the host, so on a host with other sensitive USB devices, run NUT directly on the host instead.
- The driver usually runs as the `nut` user and needs access to the USB device. Prefer a udev rule on the host that matches the vendor and product ID of the UPS (from `lsusb`) and grants the group of that user access, such as `SUBSYSTEM=="usb", ATTRS{idVendor}=="<vendor id>", ATTRS{idProduct}=="<product id>", GROUP="<gid of nut in the image>", MODE="0660"`, over `user = root` in `ups.conf`.
- Many images are based on Debian and ship a NUT version older than 2.8.3, which reports no watts for some models (see [CyberPower](#cyberpower) below). Check with `docker compose exec nut upsc ups@localhost` that `ups.realpower` appears.
- After the USB cable is unplugged and plugged in again, the driver does not always reconnect on its own. Restart the `nut` service then; HomeBlaze shows the UPS as not connected meanwhile and picks it up again on the next poll.

## Configuration

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Name` | string | "NUT Server" | Display name |
| `HostAddress` | string | null | Host name or IP address of `upsd`, without a port. Empty leaves the subject idle |
| `Port` | int | 3493 | TCP port of `upsd` |
| `PollingInterval` | TimeSpan | 10 seconds | How often to read the UPS |
| `RetryInterval` | TimeSpan | 30 seconds | Delay after a connection error |

Both intervals are limited to 1 second through 3600 seconds; zero or a negative value uses the default. A connection that cannot be established, or a request that `upsd` does not answer, fails after 10 seconds, so the server is shown as an error and reconnected after the retry interval or when the settings are saved.

`upsd` drops a client that is idle for more than 60 seconds, so with a polling interval of 45 seconds or more HomeBlaze closes the connection after each poll and opens a new one for the next poll, without showing an error in between.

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

A value that the driver does not report, or that cannot be parsed, is empty. When `upsd` reports a UPS as stale (`DATA-STALE`, `DRIVER-NOT-CONNECTED`, `UNKNOWN-UPS`), every live reading of that UPS is empty and `IsConnected` is false, while the identity keeps its last value. When `ups.status` is missing from a poll, the readings are empty too, but `IsConnected` stays true. `TotalConsumedEnergy` is always empty, because a UPS has no energy counter.

## Device Notes

### CyberPower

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
