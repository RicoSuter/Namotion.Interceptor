---
title: Installation Guide
navTitle: Installation
---

# Installation

HomeBlaze runs as a container (recommended for a permanent installation) or from source (for development).

## Docker

HomeBlaze is published as a container image for amd64 and arm64 at `ghcr.io/ricosuter/homeblaze`, so it runs on a Raspberry Pi 3, 4, 5 or Zero 2 W with a 64-bit OS. A 32-bit OS cannot run it, and neither can the original Raspberry Pi Zero W, because .NET does not support its ARMv6 CPU. See [Raspberry Pi](#raspberry-pi).

| Tag | Content |
|-----|---------|
| `X.Y.Z` | Every release |
| `X.Y`, `latest` | The repository's latest release |
| `sha-<commit>` | Master builds that pass CI |
| `edge` | The newest master commit that passes CI |

Pre-releases are only published with their exact version tag. Until the first release is published, use the `edge` tag by setting `image: ghcr.io/ricosuter/homeblaze:edge` in the compose file. Images are published from the upstream repository only; forks do not publish. GitHub Container Registry makes a new package private on its first push, so the maintainer makes it public once in the package settings.

Copy [docker-compose.yml](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/docker-compose.yml) into an empty folder, adjust the time zone (`TZ`), and start it:

```bash
docker compose up -d
```

HomeBlaze is then available at http://localhost:8080 and asks you to sign in, see [First start](#first-start). The left side of `"8080:8080"` in the `ports` section of the compose file sets the host port, for example `"8090:8080"` serves HomeBlaze on port 8090. To upgrade, run `docker compose pull` and `docker compose up -d`, or install updates from the UI with the [updater](#updater), and read [Upgrading to sign-in](#upgrading-to-sign-in) when you come from a version without a login.

### First start

HomeBlaze requires signing in. On the first start it creates the user `admin` with an empty password:

1. Open http://localhost:8080 and sign in as `admin` with an empty password.
2. Set a password when HomeBlaze asks for it, at least 10 characters.
3. Add the other people with the operation "Add User" of the `Authorization` subject, see [Authorization](authorization.md#people-and-users).

The empty password is accepted from any address until a password is set, so set it right away and keep a new installation off a network you do not trust until you have. The welcome page opens after you sign in. If you lose the password or the authentication database, see [Recovery](authorization.md#recovery): `docker compose run --rm homeblaze --reset-admin`.

### Data folder

Everything HomeBlaze keeps lives in the folder mounted at `/data` (`./data` in the compose file). See [Configuration](configuration.md#data-folder) for the folder layout and the settings that control it.

On the first start, when `Root.json` does not exist, HomeBlaze copies a starting set into the folder: a welcome page, a help page, this documentation, an empty plugin list, a SQLite history store that records to `History/Sqlite`, a `Host system` subject in `Services/HostSystem.json` and an `Installation` subject in `Services/Installation.json` (see [Version and Updates](updates.md)). Existing files are never overwritten, except for the documentation described below. The demo devices and sample plugins are only available when running from source.

Back up HomeBlaze by copying this folder. Stop HomeBlaze first (`docker compose stop`) so the SQLite history and the authentication database are copied in a consistent state. The folder holds `authentication.db`, which stores the users, their password hashes and the roles, and `authentication.db.seeded` next to it. Restoring an old backup brings back the users and roles of that time, including users you removed since and their old passwords, and an empty password of `admin` that was not changed yet. If you set `Authentication:Database` to a file outside the folder, back that file up as well. The container runs as root, so on Linux the files in `./data` belong to root and editing them on the host needs `sudo`. A copy of the whole folder contains the secret keys in `DataProtection-Keys` and the passwords and API keys in `Secrets.json`, so store it as carefully as the installation itself; see [Configuration](configuration.md#data-folder) for how to revoke the keys. A backup of only `Files/`, `History/` and `AutomationState/` contains no secrets, users or roles: after restoring it, enter the secrets again in the edit dialogs.

The documentation in `Files/Docs` belongs to the image. On every start, HomeBlaze deletes the folder and copies the documentation of the running image into it, so keep your own pages outside `Files/Docs`: anything added or changed there is lost on the next start. If that fails, for example because the disk is full, HomeBlaze logs a warning and starts anyway.

To keep `Files/Docs` as it is, set the seed directory to an empty string in the compose file after the first start. The quotes are required, because an entry without a value keeps the image's seed directory:

```yaml
    environment:
      HomeBlaze__SeedDirectory: ""
```

While the setting is empty, a new data folder is not filled with the starting set either.

### Restart policy and plugins

The compose file sets `restart: unless-stopped`, which `Shut down` on the Installation subject, an operation for full administrators, relies on: it exits with code 0 and the policy starts HomeBlaze again, which loads updated plugins. `restart: always` works too; `restart: on-failure` does not restart a clean exit. Add `stop_grace_period` to the `homeblaze` service when a plugin needs longer than the 10 seconds Docker allows by default to stop. Beyond 30 seconds, the host's shutdown timeout must be raised as well, because the host then cancels the stop of the services that are still stopping. For the plugin update flow, see [Installing and Updating a Plugin](../architecture/design/plugins.md#installing-and-updating-a-plugin).

### Optional services

| Profile | Service | Address |
|---------|---------|---------|
| `seq` | Seq log server, receives logs and traces | http://localhost:5341 |
| `updater` | Installs updates from the UI, see [Updater](#updater) | none |

Seq reads a secret from a `.env` file next to the compose file. Create it once before the first start of the profile:

```bash
echo "SEQ_ADMIN_PASSWORD=$(openssl rand -hex 16)" >> .env
docker compose --profile seq up -d
```

With the `updater` profile in `.env`, list both profiles instead, see [Updater](#updater).

Keep `.env`: Seq creates the user `admin` with `SEQ_ADMIN_PASSWORD` on its first start and asks for a new password at the first login.

HomeBlaze sends its logs and traces to Seq through `ConnectionStrings__seq`. Without the `seq` profile the export fails silently and HomeBlaze keeps working; remove the setting if you never use Seq. See [Monitoring](monitoring.md).

MCP clients connect to `http://<host>:8080/mcp` using the MCP Streamable HTTP transport. The compose file enables MCP, but `/mcp` refuses every client until an administrator creates the key of the built-in user `mcp` with its operation "Create Key". The clients send the key as a bearer token, see [Connecting MCP Clients](authorization.md#connecting-mcp-clients). They get the roles of `mcp`, which is `reader` by default, so they can read but not write; to let them write, change its roles, see [Anonymous and MCP](authorization.md#anonymous-and-mcp).

### Updater

The updater lets the `Install update` operation of the Installation subject pull and restart HomeBlaze, so an update needs no shell on the host. `Install update` asks for confirmation and requires a full administrator, so agents, automations and MCP clients cannot run it; `Check for updates` is an ordinary operation, see [Updates](updates.md#install-updates). Turn it on once in the folder of the compose file:

```bash
printf "\nCOMPOSE_DIR='%s'\nCOMPOSE_PROFILES=updater\n" "$PWD" >> .env
chmod 600 .env
docker compose up -d
```

`COMPOSE_DIR` is the absolute path of this folder. The updater mounts it at the same path, read-only except for `data/`, so compose finds `./data` on the host. Update it when the folder moves. Enabling the profile without `COMPOSE_DIR` makes compose refuse to start the updater because of a missing path. `COMPOSE_DIR` must be the folder that contains the compose file: a wrong path that exists makes the updater watch another data folder, and HomeBlaze then shows the updater as not available.

`COMPOSE_PROFILES` keeps the profile on for every later `docker compose up -d`. To use Seq as well, list both profiles, `COMPOSE_PROFILES=updater,seq`, and run plain `docker compose up -d`, since `--profile` replaces the list in `.env`. Without these lines nothing changes.

The updater holds the Docker socket, which gives it root access to the host. It can read the compose folder, including `.env`, and writes only `data/`. It runs only Docker's official `docker:cli` image and the script in the compose file, and listens on no port. Keep the compose folder dedicated to HomeBlaze, never a home directory. Anything that can write the data folder can request an update.

On hosts that enforce SELinux, for example Fedora, RHEL and Podman machines, the updater cannot reach the socket. Add a `docker-compose.override.yml` next to the compose file:

```yaml
services:
  updater:
    security_opt:
      - label=disable
```

To turn the updater off, remove the two lines from `.env` and run `docker compose --profile updater rm -sf updater`.

An install keeps the previous image on the host; `docker image prune` removes unused ones.

The compose of the updater may compute the configuration of the container differently from the compose on the host. The first install after running `docker compose up -d` on the host can therefore recreate HomeBlaze although no newer image exists; later installs only recreate it for a new image or a changed `homeblaze` service.

### Security

HomeBlaze requires signing in, see [Authorization](authorization.md). Use HTTPS for anything beyond a trusted network, for example behind a reverse proxy that terminates TLS and supports WebSockets, and tell HomeBlaze which proxy to trust, see [Remote Access](authorization.md#remote-access). The external `/mcp` endpoint is separate from signing in: it requires the key of the user `mcp` and is closed until that key exists. Set [AllowedHosts](configuration.md#allowedhosts) to the names and addresses you open it with, so that a web page on the internet cannot control it by pointing its own name at it. The container runs as root so it can write the data folder and access GPIO devices. The lines for USB serial sticks let it reach more of the host, see [Hardware and discovery](#hardware-and-discovery).

### Upgrading to sign-in

A version with sign-in changes what a running installation does on the first start:

- **Signing in is required.** Every page needs a user. Wall tablets, kiosks and bookmarks that opened HomeBlaze without a login show the sign-in dialog after the upgrade: sign in once on the device with "Keep me signed in", or give the built-in user `anonymous` a role on a network you trust, see [the wall tablet recipe](authorization.md#wall-tablet). A visitor who is not signed in sees nothing until then.
- **`admin` is created** with an empty password, the setting "Administrator" and no roles on the first start. Set its password at once, see [First start](#first-start).
- **`/mcp` requires a key.** It refuses every client until you create the key of the built-in user `mcp` with "Create Key". Then add the key to each client, see [Connecting MCP Clients](authorization.md#connecting-mcp-clients).
- **The `ReadOnly` setting of `McpServer` is gone.** The roles of the built-in user `mcp` decide what `/mcp` clients may do, `reader` by default, which keeps them read-only. If you set it to false to allow writes, in `appsettings` or in your compose file, give `mcp` the role `operator` instead; the setting is ignored, so remove it.
- **Back up the authentication database**, see [Data folder](#data-folder). It is part of the data folder by default.
- **Downgrading** to a version from before sign-in removes sign-in entirely: every page and `/mcp` are open again to anyone who reaches the server, as they were before. Going back between versions with sign-in after a database migration is not supported and may fail. Restore the backup of the data folder taken before the upgrade, or run the newer version again.
- **Configuration is administration.** People change configuration only as full administrators; an `operator` reads, writes state and runs operations. Agents create no Markdown files, and a person chats with an agent and reads its shared history only with a role that names the opt-in tag `agent-chat`, or as a full administrator, see [Authorization](authorization.md#who-may-chat-with-an-agent).
- **Custom roles in an `Authorization.json` are not read.** Create them again, see [Custom Roles](authorization.md#custom-roles). Until then, every principal that names one, such as an agent, is denied everything. Before you create a role with deny rules, remove the agents that use it, also through another role, or set their whole `roles` list to `[]`: a new role is empty, so their other roles would otherwise apply without its deny rules. Restore them once the rules are saved.
- **Forwarded headers** from a reverse proxy are applied only for the proxies you list in `Authentication:ForwardedHeadersKnownNetworks` or `Authentication:ForwardedHeadersKnownProxies`. HomeBlaze refuses to start when `ASPNETCORE_FORWARDEDHEADERS_ENABLED` is `true`, so remove that variable from your container or service configuration and list the proxy instead.

### Raspberry Pi

On Raspberry Pi OS based on Debian 13 (trixie), 64-bit, install Docker and Compose from the Debian packages:

```bash
sudo apt install docker.io docker-compose
```

This gave Docker 26.1 and Docker Compose 2.26, which runs as `docker compose`. The commands in this documentation need `sudo` in front of them, or add your user to the `docker` group with `sudo usermod -aG docker $USER` and log out and in again. Group membership is root-equivalent on the host, like the Docker socket of the [updater](#updater).

Measured on a Raspberry Pi Zero 2 W with 416 MB usable RAM, running HomeBlaze, the updater and Docker:

- HomeBlaze used about 160 MB resident memory, and at least 140 MB stayed available, also during an install.
- Pulling the 395 MB image over 2.4 GHz WLAN took about 1.5 to 2 minutes. The UI was slow meanwhile, with requests often taking more than 2 seconds, because the device was busy extracting the image.
- While the container was recreated, HomeBlaze was unreachable for about 40 seconds.

`docker stats` shows `0B` memory on Raspberry Pi OS because its kernel command line contains `cgroup_disable=memory`. To see the numbers, add `cgroup_enable=memory` to the end of the single line in `/boot/firmware/cmdline.txt` and reboot. Nothing in HomeBlaze depends on it.

Optional: WLAN power saving is on by default, which showed as an idle link rate of 1 Mbit/s, latency spikes up to about 65 ms and a few one-minute disconnects in a week. For a Pi used as a server, turn it off with a NetworkManager config file, which survives the regeneration of netplan connections on boot:

```bash
printf '[connection]\nwifi.powersave = 2\n' | sudo tee /etc/NetworkManager/conf.d/wifi-powersave-off.conf
sudo systemctl restart NetworkManager
```

### Hardware and discovery

- Raspberry Pi 3, 4, 400, Zero 2 W and Compute Module 3 and 4 GPIO: uncomment the `/dev/gpiomem` device and the two `/sys` volumes in the compose file, see [GPIO](../devices/Gpio.md#docker). GPIO on Raspberry Pi 5 is not supported in the container yet: Pi 5 exposes `/dev/gpiochip*` instead of `/dev/gpiomem` and needs the `libgpiod` library, which the image does not include. See [GPIO](../devices/Gpio.md#linux-dependencies) for the library requirement.
- USB serial sticks, such as a Z-Wave stick: uncomment the `/dev` and `dev-pts` volumes, `tmpfs` and `device_cgroup_rules` of `homeblaze`, and the `dev-pts` volume at the end of the compose file. The container can then open USB serial ports (`/dev/ttyACM*` and `/dev/ttyUSB*`), and every stick shows in **Ports found** under its `/dev/serial/by-id/...` path, including one plugged in or replugged while HomeBlaze runs. It also sees every device node of the host and can open the ones Docker always allows, which then include the host's console; `dev-pts` and `tmpfs` keep it away from the host's terminals and shared memory. A controller on another serial port, such as a GPIO board on `/dev/ttyAMA0`, needs its own entry in `device_cgroup_rules` with the major number that `ls -l /dev/<device>` shows, such as `"c 204:* rmw"`. With the `/dev` volume, a `devices:` entry must keep the host path: a node under another path is not created.
- Rootless Podman rejects `device_cgroup_rules`. There, keep these lines commented, pass the stick with `devices:` and its `/dev/serial/by-id/...` path on both sides, and add `group_add: [keep-groups]` so the container keeps the `dialout` group of your user. The container then has only this stick, which must be plugged in when it starts, and needs a restart after the stick was replugged.
- On hosts that enforce SELinux, a stick shows in **Ports found** but cannot be opened until `homeblaze` gets `label=disable`, as the [updater](#updater) does. Never add `:z` or `:Z` to the `/dev` volume, which would relabel the host's `/dev`.
- The Hue bridge has no IP address setting. HomeBlaze discovers it by trying the Philips cloud discovery endpoint, mDNS, SSDP and a local network scan, in that order. In Docker's default network only the cloud endpoint works, and Philips rate-limits it. For reliable discovery, run HomeBlaze with `network_mode: host` on Linux instead.
- Sonos: in Docker's default network, multicast discovery does not find the speakers and the speakers cannot reach the container's own address to deliver events. Set `SeedHost` to a speaker IP and `EventCallbackHost` to the host IP, and publish the event port (`"6329:6329"`), or use host networking. See [Sonos](../devices/Sonos.md).
- The Discover page of the create dialog finds most devices by multicast and broadcast, which do not reach a container in Docker's default network, so it needs host networking.
- Host networking bypasses the compose service names: remove the `ports` section, and set `ConnectionStrings__seq` to `http://localhost:5341` (Seq is published on the host at port 5341). HomeBlaze then listens directly on host port 8080; if that port is taken, for example by another HomeBlaze instance, set `ASPNETCORE_HTTP_PORTS` to a free port such as `"8090"`.

### Licenses

HomeBlaze is licensed under the MIT license. The folder `/app/Licenses` of the image contains this license and the licenses of third-party software. Start with `THIRD-PARTY-NOTICES.txt`.

## From source

### Prerequisites

- .NET 10 SDK
- A modern web browser

### Steps

1. Clone the repository
2. Run `dotnet run --project src/HomeBlaze/HomeBlaze`
3. Open http://localhost:5192

HomeBlaze then uses the development data folder `src/HomeBlaze/HomeBlaze/Data`, which contains demo devices, sample plugins and this documentation. Started this way, it signs every visitor in as `admin`, which is meant for development only, see [Automatic Sign-In](configuration.md#automatic-sign-in). To run HomeBlaze together with Seq, see [Aspire](../development/aspire.md).
