---
title: NUT
icon: BatteryChargingFull
---

# NUT

Reads the uninterruptible power supplies (UPS) of a Network UPS Tools (NUT) server. One `NutServer` connects to the `upsd` daemon over TCP, polls every UPS it monitors and shows each one as a `NutUps` child with its battery level, remaining runtime, power, load, voltages, frequencies, temperature and status (online, on battery, battery low, replace battery, overload). Everything is read only: HomeBlaze sends no commands, no `SET` requests and no shutdown signals, and it does not act as an `upsmon` client.

## Supported Devices

- Any UPS that a NUT driver supports, see the [NUT hardware compatibility list](https://networkupstools.org/stable-hcl.html).
- Verified on a CyberPower CP1600EPFCLCD over USB with NUT 2.8.1 (Ubuntu 24.04), with `upsd` on the same host as HomeBlaze.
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

The values are not authenticated either. Anyone who can answer on the network path, or pose as the `upsd` host, can forge them, for example report "on battery" or "battery low". When automations act on these values, run NUT on the same host as HomeBlaze (see below) or use a dedicated network segment between HomeBlaze and `upsd`. HomeBlaze bounds what it accepts from the server (the number of UPS and variables, the size of a reply and the length of text values), but it cannot tell a forged value from a real one.

## Setup on the Same Host as HomeBlaze

When the UPS is wired to the host that runs HomeBlaze, keep `upsd` on the loopback address so that nothing else on the network can reach it. This works when HomeBlaze runs directly on the host or in a container with `network_mode: host` (which HomeBlaze uses for the discovery of devices such as Hue bridges).

1. Install the NUT server from the distribution, for example `sudo apt install nut-server` on Debian or Ubuntu. The package also installs udev rules that give the `nut` user access to supported USB UPS. A UPS that was plugged in before the install gets the access only after it is plugged in again or after `sudo udevadm trigger --subsystem-match=usb --action=add`.
2. Set `MODE=netserver` in `/etc/nut/nut.conf`.
3. Define the UPS in `/etc/nut/ups.conf`, for example:

   ```ini
   [ups]
       driver = usbhid-ups
       port = auto
       desc = "UPS"
   ```

4. Set `LISTEN 127.0.0.1 3493` in `/etc/nut/upsd.conf`.
5. Restart the services, for example `sudo systemctl restart nut-driver-enumerator.service nut-server.service`, and check with `upsc ups@127.0.0.1` that the values appear.
6. In HomeBlaze, set `HostAddress` to `localhost` and `Port` to 3493.

A HomeBlaze container on a bridge network cannot reach the host's loopback address; use the [Docker Compose setup](#setup-with-docker-compose) there instead.

## Setup with Docker Compose

When HomeBlaze runs in Docker Compose on the host that is wired to the UPS, run NUT as a second service in the same compose file. HomeBlaze then reaches `upsd` by its service name over the internal compose network, and port 3493 is never published to the network, which avoids the missing authentication and encryption entirely. A HomeBlaze container with `network_mode: host` cannot use service names; publish the port on the loopback address only (`ports: ["127.0.0.1:3493:3493"]`) and set `HostAddress` to `localhost` instead.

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
    # Allows using USB character devices (major 189); dropping MKNOD keeps the container from creating device nodes.
    cap_drop:
      - MKNOD
    device_cgroup_rules:
      - "c 189:* rw"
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
- Do not map the whole `/dev/bus/usb` with `devices:`, and do not run the container privileged. The cgroup rule above allows access to USB devices only, and dropping the `MKNOD` capability keeps the container from creating device nodes; the rule still allows using any USB device that is already present under `/dev/bus/usb`, and the read only mount keeps the container from changing that folder. Mapping a single symlink such as `/dev/ups` does not work with `usbhid-ups`, because the driver looks for the UPS under `/dev/bus/usb` by vendor and product ID. The rule still allows every USB device on the host, so on a host with other sensitive USB devices, run NUT directly on the host instead.
- The driver usually runs as the `nut` user and needs access to the USB device. Prefer a udev rule on the host that matches the vendor and product ID of the UPS (from `lsusb`) and grants the group of that user access, such as `SUBSYSTEM=="usb", ATTRS{idVendor}=="<vendor id>", ATTRS{idProduct}=="<product id>", GROUP="<gid of nut in the image>", MODE="0660"`, over `user = root` in `ups.conf`.
- Many images are based on Debian and ship a NUT version older than 2.8.3, which reads no watts from some models, so `Power` is derived from the load (see [Power](#power) and [CyberPower](#cyberpower) below). Check with `docker compose exec nut upsc ups@localhost` which variables appear.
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

`upsd` drops a client that is idle for more than 60 seconds, so with a polling interval of 45 seconds or more HomeBlaze closes the connection after each poll and opens a new one for the next poll, without showing an error in between. `IsConnected` of the server stays true while the connection is closed between polls, because the next poll reconnects.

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
| `Power` | Watt | Real power of the load, marked as estimated, see [Power](#power) |
| `Load` | fraction 0 to 1 | Load (`ups.load`) |
| `ApparentPower` | VoltAmpere | Apparent power (`ups.power`) |
| `NominalPower` | Watt | Rated real power (`ups.realpower.nominal`) |
| `NominalApparentPower` | VoltAmpere | Rated apparent power (`ups.power.nominal`) |
| `InputVoltage` | Volt | Input voltage (`input.voltage`) |
| `OutputVoltage` | Volt | Output voltage (`output.voltage`) |
| `BatteryVoltage` | Volt | Battery voltage (`battery.voltage`) |
| `StatusFlags` | - | The raw status tokens (`ups.status`) |
| `Alarm` | - | Alarm text (`ups.alarm`) |
| `InputFrequency` | Hertz | Input frequency (`input.frequency`) |
| `OutputFrequency` | Hertz | Output frequency (`output.frequency`) |
| `SelfTestResult` | - | Result of the last self-test (`ups.test.result`) |
| `Temperature` | DegreeCelsius | UPS temperature (`ups.temperature`) |
| `Manufacturer`, `Model`, `SerialNumber`, `SoftwareVersion`, `Description` | - | Identity of the UPS |
| `IsConnected` | - | Whether the readings are current |
| `LastUpdated` | - | Time of the last successful poll |

A value that the driver does not report, or that cannot be parsed, is empty. When `upsd` reports a UPS as stale (`DATA-STALE`, `DRIVER-NOT-CONNECTED`, `UNKNOWN-UPS`), every live reading of that UPS is empty and `IsConnected` is false, while the identity keeps its last value. When `ups.status` is missing from a poll, the readings are empty too, but `IsConnected` stays true. `TotalConsumedEnergy` is always empty, because a UPS has no energy counter.

Which variables a UPS reports depends on the model and the NUT version. Battery charge, runtime and voltage, load, input voltage and the self-test result are common; frequencies, output voltage and apparent power are missing on simpler models such as the APC Back-UPS, and a temperature is reported by few models only.

### Power

`Power` is `ups.realpower` when the UPS reports it as a number. Otherwise it is `ups.load` times `ups.realpower.nominal` when both are reported, and empty when one of them is missing. It is always marked as estimated, because consumer UPS often have no power meter and the firmware may derive `ups.realpower` from the load too, so the value can be coarse. APC Back-UPS, and CyberPower with NUT older than 2.8.3, report no `ups.realpower`, so their watts come from the load.

## Device Notes

### CyberPower

- With NUT 2.8.3 or newer, `usbhid-ups` reads `ups.realpower` and `ups.temperature` directly from a CyberPower UPS where the model reports them. With older NUT, `Power` comes from the load (see [Power](#power)) and `Temperature` stays empty. Debian 12 ships NUT 2.8.0 and Debian 13 ships 2.8.1, so a newer build or a backport is needed for the direct values.
- There is no energy counter, so `TotalConsumedEnergy` stays empty.
- The CP1600EPFCLCD on NUT 2.8.1 reports `ups.load` in whole percent and `ups.realpower.nominal` of 1000 W, so `Power` moves in steps of 10 W. It reports no frequencies, no apparent power and no firmware version.
- `Power` is the output to the protected devices, derived from the load. A meter in front of the UPS shows more, because it also measures the UPS's own consumption and battery charging. On the CP1600EPFCLCD at about 100 W input, the meter in front read 30 to 40 W more than `Power`, and `Power` stayed at 60 W while the input varied between 93 and 103 W. Use the UPS value for the state and a rough load, and a separate meter for consumption and energy.

## Interfaces

NutUps implements:

- `IUninterruptiblePowerSupply` - battery level, runtime and status
- `IPowerSensor` - power of the load
- `ITemperatureSensor` - UPS temperature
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
