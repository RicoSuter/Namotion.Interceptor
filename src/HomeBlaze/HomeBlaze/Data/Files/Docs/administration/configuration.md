---
title: Configuration
navTitle: Configuration
---

# Configuration

HomeBlaze reads its runtime configuration from the standard ASP.NET Core configuration sources:

1. `appsettings.json`
2. `appsettings.{Environment}.json` (e.g., `appsettings.Development.json`)
3. Environment variables
4. Command-line arguments

This page documents the HomeBlaze-specific settings. For managing subjects and the object graph, see [Subjects, Storage & Files](subjects.md).

---

## Logging

Standard ASP.NET Core logging configuration:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning",
      "System.Net.Http.HttpClient": "Warning"
    }
  }
}
```

Category-level overrides use the fully qualified type name (or prefix) as the key.

`System.Net.Http.HttpClient` is set to `Warning` because devices are polled over HTTP every few seconds, and at `Information` every request writes four log entries. To see the requests of a device that uses the shared HTTP clients (see below) while troubleshooting, set it to `Information`, for example with the environment variable `Logging__LogLevel__System.Net.Http.HttpClient=Information`.

The shared HTTP clients of HomeBlaze give up connecting after 10 seconds, so an unreachable device is detected quickly. Ecowitt, Sonos, Wallbox, Pushover and the update check use them, and Shelly does when it polls a device without a password; FritzBox, Hue, MyStrom, Nuki, cameras with ONVIF and all other Shelly requests create their own connections. A request that is connected has no further limit unless the device sets one.

---

## AllowedHosts

Restricts which `Host` header values the server will accept. `*` allows any host and is the default.

List the names and IP addresses that you open HomeBlaze with, separated by semicolons and without a port. A web page on the internet can point its own name at HomeBlaze in your network (DNS rebinding), and the browser that shows the page could then control HomeBlaze. With a list, HomeBlaze refuses the unknown name. With `*`, such a page also passes the origin check of the app, see [Known Limits](authorization.md#known-limits).

```json
{
  "AllowedHosts": "192.168.1.50;homeblaze.local;localhost"
}
```

In a container, set the environment variable `AllowedHosts` to the same value. Any other name or address gets the error 400, also from MCP clients, a reverse proxy and health probes, so add the ones they use.

---

## Data folder

HomeBlaze keeps everything it stores in one data folder: the folder that contains the root configuration file `Root.json`. Relative paths in the configuration resolve against this folder. Mount the folder, not a single file such as `Root.json`, since HomeBlaze may replace a file by writing a new one next to it.

```
Data/
├── Root.json            root configuration
├── Secrets.json         values of secret configuration properties
├── Files/               devices, dashboards, pages, Plugins.json, docs
├── Agents/              timeline, memory, chat session, run count and CLI working directory of AI agents
├── AutomationState/     current state and last runs of automations, one checkpoint file each
├── DataProtection-Keys/ ASP.NET Core keys that keep antiforgery tokens valid across restarts
├── authentication.db    users, password hashes and roles (and authentication.db.seeded next to it)
├── History/Sqlite/      SQLite history
├── OpcUa/               OPC UA certificates
└── Plugins/             optional local plugin feed, once a provider lists it in its feeds
    └── Cache/           downloaded plugin packages
```

When running from source, the data folder is `src/HomeBlaze/HomeBlaze/Data`. The container image uses `/data`; see [Installation](installation.md#data-folder).

`DataProtection-Keys/` holds the secret keys that sign the browser's connection to the UI and any sign-in, so treat the folder and every backup of it like a password, or encrypt it with a certificate (see [HomeBlaze:DataProtection](#homeblazedataprotection)). To revoke the keys, for example after a backup leaked or in a copy of the data folder that runs as a second instance, stop HomeBlaze, delete the folder and start it again. Open browser tabs then need a reload, and everyone has to sign in again, because the session cookie is encrypted with these keys.

`Secrets.json` holds the values of secret configuration properties, such as passwords and API keys, so that no secret is stored in `Files/`. The exception is the `apiKey` of a plugin feed, which stays in the file of its provider, see [Plugin System](../architecture/design/plugins.md#configuration). A file in `Files/` references a secret as `$secret:` followed by a random key, for example `"password": "$secret:9f2c41d07a6b4e1c8d3f5a2b7e9c0d14"` in a JSON file or `Password=$secret:9f2c41d07a6b4e1c8d3f5a2b7e9c0d14` in a block of a page. A value entered in the edit dialog is stored there when the subject is saved.

A secret can also be typed into a file in plaintext, by hand or in the raw editors of the UI. HomeBlaze then moves it to `Secrets.json` and writes a reference in its place, in JSON files and in pages (`.md` and `.markdown`). It does so when it reads the file: when it finds a new file, also on the first start, and when the file was changed outside HomeBlaze. It writes the converted file back only if the file still has the content it converted, which makes overwriting a change made at the same moment unlikely. It also does so when a raw editor saves the file, which then shows the reference instead of the plaintext, and whenever HomeBlaze saves a page. Such a save fails without writing the file when `Secrets.json` cannot be written. `Root.json` is converted when it is loaded and written back as UTF-8. The conversion keeps keys the type does not know, such as a misspelled name, and moves a plaintext secret also when the file or block has another value that cannot be read; such a block still shows as an error until that value is corrected. Metadata files (`*.metadata.json`) hold no configuration and are not converted, and neither is a file that is not valid UTF-8 or valid in the encoding its byte order mark names, which is logged; save such a file as UTF-8. Only a value of exactly that form, `$secret:` followed by 32 lowercase hexadecimal digits, is read as a reference; enter a secret of that form in the edit dialog instead.

The file is plaintext, created with permissions that let only the user HomeBlaze runs as read it on Linux and macOS. Anyone who can log in as that user or as root can read it, so limit who can log in, run HomeBlaze as its own user, and in Docker keep the data folder on a volume only the container uses. HomeBlaze reads the file once at startup and replaces it with the values it holds in memory whenever a secret is stored, so stop HomeBlaze before restoring or editing `Secrets.json`: a running HomeBlaze overwrites the file on its next secret change, such as a token a device renews, and the restored or edited entries are lost. Each secret keeps its key, and a changed value replaces its entry, so a token that a device renews often does not make the file grow. A changed value is stored when its subject is saved, before the file of the subject is written. When that save is refused or fails, a file that already references the secret reads the new value, while a newly entered secret is only stored and not yet referenced until the next save that succeeds, and the other values of the file stay as they were until the next save that succeeds. Entries of removed secrets stay until a later cleanup. A `Secrets.json` that is not a valid JSON object of string values stops the start, so a restored copy must be complete. A reference whose key is missing, for example after restoring `Files/` without `Secrets.json`, leaves its property empty with a warning in the log until the secret is entered again, which stores it under the same key, or under a new one while another secret property references that key too, such as in a copy of the file. A copied file keeps using the secrets of the original until a secret of the copy is changed, which then gets its own entry, and so does a reference copied to another secret property.

`AutomationState/` holds one checkpoint file per automation with its current state and last runs, described in [Automations: The checkpoint](automation.md#the-checkpoint).

`OpcUa/` holds the certificate stores of the OPC UA client and server subjects, `OpcUa/Client/Pki` and `OpcUa/Server/Pki`, described in [OPC UA](opc-ua.md#certificates).

`Plugins/Cache` only holds packages that HomeBlaze downloads again when they are missing, so it can be excluded from backups as long as the configured feeds still serve those package versions. Plugins are configured in plugin provider files such as `Files/Plugins.json`, which can live anywhere in the subject tree. See [Plugin System Design](../architecture/design/plugins.md#configuration) for the fields, and [Installing and Updating a Plugin](../architecture/design/plugins.md#installing-and-updating-a-plugin) for a local feed folder below the data folder.

---

## HomeBlaze:RootConfigFile

Root configuration file. Its folder is the data folder. A relative path resolves against the working directory; an empty value uses the default.

| Setting | Default |
|---------|---------|
| `HomeBlaze:RootConfigFile` | `Data/Root.json` |

Override example:

```json
{
  "HomeBlaze": {
    "RootConfigFile": "/srv/homeblaze/Root.json"
  }
}
```

The container image sets it to `/data/Root.json`.

---

## HomeBlaze:SeedDirectory

Folder that is copied into the data folder on the first start, when the root configuration file does not exist. Existing files are never overwritten, and the root configuration file is copied last, so an interrupted copy is completed on the next start.

Its `Files/Docs` folder is the exception: it replaces `Files/Docs` in the data folder on every start. See [Installation](installation.md#data-folder).

| Setting | Default |
|---------|---------|
| `HomeBlaze:SeedDirectory` | not set (nothing is copied) |

Override example:

```json
{
  "HomeBlaze": {
    "SeedDirectory": "/opt/homeblaze/Seed"
  }
}
```

The container image sets it to `/app/Seed`, which holds the starting set described in [Installation](installation.md#data-folder).

---

## HomeBlaze:DataProtection

Certificate that encrypts the keys in `DataProtection-Keys/`. Without it, the keys are stored unencrypted on Linux and macOS, readable only by the user HomeBlaze runs as, and encrypted with the Windows account (DPAPI) on Windows. With it, a copy of the data folder, such as a backup, is useless without the certificate.

| Setting | Default |
|---------|---------|
| `HomeBlaze:DataProtection:CertificatePath` | not set (no certificate) |
| `HomeBlaze:DataProtection:CertificatePassword` | not set (no password) |

The certificate is a PKCS#12 file (`.pfx`) with its private key. A relative path resolves against the working directory. Keep it outside the data folder and out of its backups, otherwise it protects nothing. HomeBlaze does not start when the file is missing, has no private key or the password is wrong.

Create one, for example valid for ten years:

```bash
openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=HomeBlaze Data Protection" -keyout key.pem -out cert.pem
openssl pkcs12 -export -inkey key.pem -in cert.pem -out data-protection.pfx -passout pass:
rm key.pem cert.pem
```

In the compose file, mount it as a secret:

```yaml
services:
  homeblaze:
    environment:
      HomeBlaze__DataProtection__CertificatePath: /run/secrets/data-protection.pfx
    secrets:
      - data-protection.pfx

secrets:
  data-protection.pfx:
    file: ./secrets/data-protection.pfx
```

Keys written before the certificate was set stay unencrypted and in use, and keys encrypted with a certificate cannot be read without it. So after setting, replacing or removing the certificate, stop HomeBlaze and delete `DataProtection-Keys/` before starting it again.

---

## Authentication

Controls the authentication database and how HomeBlaze trusts a reverse proxy. Users, roles and sign-in are described in [Authorization](authorization.md).

```json
{
  "Authentication": {
    "Database": "/data/authentication.db",
    "ForwardedHeadersKnownNetworks": ["172.18.0.0/16"],
    "ForwardedHeadersKnownProxies": []
  }
}
```

| Setting | Type | Default | Description |
|---------|------|---------|-------------|
| `Authentication:Database` | path | `authentication.db` in the data folder | The SQLite file with the users, their password hashes and the roles. It stays outside the browsable `Files` storage. It is read from `appsettings` because it must be known before anyone can sign in. Use an absolute path |
| `Authentication:ForwardedHeadersKnownNetworks` | list of CIDR networks | empty | Networks of reverse proxies whose `X-Forwarded-For`, `-Proto` and `-Host` headers are trusted, such as `10.0.0.0/8` |
| `Authentication:ForwardedHeadersKnownProxies` | list of addresses | empty | Addresses of reverse proxies whose forwarded headers are trusted |
| `Authentication:AutoSignIn` | user name | not set (off) | Signs every visitor in as this user, only for test instances, see [Automatic Sign-In](#automatic-sign-in) |

Without a trusted network or proxy no forwarded header is applied, because any client could send one to spoof its address, scheme or host. A proxy that terminates TLS must be listed, or the session cookie is not marked secure and the sign-in dialogs show the warning about unencrypted HTTP. An address that is no valid network in CIDR notation stops the start with a message naming the setting. HomeBlaze refuses to start when `ASPNETCORE_FORWARDEDHEADERS_ENABLED` is `true`, because ASP.NET Core would then apply forwarded headers a second time at the start of the pipeline, which lets a client in a listed network choose its address. Remove the variable and list the proxy in `Authentication:ForwardedHeadersKnownNetworks` or `Authentication:ForwardedHeadersKnownProxies` instead. See [Remote Access](authorization.md#remote-access).

Changing `Authentication:Database` to a file that does not exist creates a new database, which is seeded like a first start: `admin` with an empty password and none of the earlier users or roles, because the marker `authentication.db.seeded` belongs to the database file and the new file has none. Move the file instead of pointing the setting at a new one when you want to keep them. See [First Start](authorization.md#first-start) for what the marker guarantees.

### Automatic Sign-In

`Authentication:AutoSignIn` is for test instances, never for a real installation: everyone who reaches the instance is signed in as the user it names, without a password. It is off unless it is set, and every start with it logs a warning. The launch profiles in `HomeBlaze/Properties/launchSettings.json` set it to `admin`, so an instance started from the repository needs no sign-in.

- **Signing in**: opening a page signs the visitor in with an ordinary session, which has the roles of that user and ends with the browser. Nobody is signed in when the user does not exist, is built in, is locked, or must change an initial password, as any visitor could otherwise set a password for them.
- **Turning it off**: after a restart without the setting, or with another user in it, the automatic sessions of the earlier user are refused. People who signed in with a password stay signed in. What visitors changed stays as well: with the rights of an administrator, anyone could add users, reset passwords or create the key of `mcp`. So do not turn a test instance into a real one without checking its users and that key, or start with a new authentication database.
- **Address**: open the instance as `localhost` or by its IP address. Under any other host name the sign-in dialog shows as usual, so that a web page that makes its own host name point to the instance (DNS rebinding) is not signed in. A reverse proxy that passes `localhost` or an IP address as the host gets its visitors signed in too.
- **`admin`**: when the setting names `admin` and `admin` still has the empty password, the start replaces it with a random one that nobody learns, so that nobody can claim the account. A password that was set is kept. To sign in as `admin` by hand later, run [`--reset-admin`](authorization.md#recovery) and start without the setting.
- **Signing out**: shows the sign-in dialog, and that browser is not signed in automatically again until it is closed. This counts for every instance on the same host, whatever the port; deleting the cookie `HomeBlaze.SignedOut` or using a private window ends it.
- **`/mcp`**: accepts requests without a key, also under `localhost` or an IP address only. A wrong key and a request with an `Origin` header are refused as usual, and the roles stay those of the user `mcp`. The key stays required while the user of the setting does not exist, is built in, is locked by an administrator or must change an initial password.

---

## McpServer

Controls the built-in Model Context Protocol server that exposes the knowledge graph to AI agents.

```json
{
  "McpServer": {
    "Enabled": false
  }
}
```

| Setting | Type | Default | Description |
|---------|------|---------|-------------|
| `McpServer:Enabled` | bool | `true` in Development, `false` otherwise | Registers the MCP server and maps the `/mcp` endpoint. The built-in agents do not need it |

There is no read-only setting. What clients of `/mcp` may do is decided by the roles of the built-in user `mcp`, `reader` by default, which reads and runs queries, except the [unfiltered queries](authorization.md#unfiltered-queries) but writes nothing and runs no operation, with the [system rules](authorization.md#system-rules): they cannot read secrets, write configuration, run operations that require confirmation, reach agents, or change the `Authorization` subject, roles and users. They read roles and users only with a role that names the opt-in tag `access-control`, see [Security Auditor](authorization.md#security-auditor), and never the private details or the account state of a user. All clients share these roles; a role per client is not available yet. Change the roles with the operation "Set Roles" of the user `mcp` below the `Authorization` subject. Built-in agents use their own roles instead, which also decide their tools, see [AI Agents](ai-agents.md#tools-and-permissions).

The endpoint is closed until an administrator creates the key of the user `mcp`, which clients must send as a bearer token, in Development as well, unless [Automatic Sign-In](#automatic-sign-in) is on. Roles and key are described in [Anonymous and MCP](authorization.md#anonymous-and-mcp), and the settings of the clients in [Connecting MCP Clients](authorization.md#connecting-mcp-clients).

### Example: Development override

`appsettings.Development.json` enables the MCP server for local testing, which needs a key as well unless [Automatic Sign-In](#automatic-sign-in) is on:

```json
{
  "McpServer": {
    "Enabled": true
  }
}
```

### Example: Production

`appsettings.json` enables MCP in production. Give `mcp` only the roles its clients need, then create its key:

```json
{
  "McpServer": {
    "Enabled": true
  }
}
```

Every client that has the key reaches the graph through `/mcp` with the access of the roles of `mcp`; without a key, the endpoint refuses every request. For the design, see [Security Design](../architecture/design/security.md).

---

## Telemetry

HomeBlaze always serves the health endpoints `/health` and `/alive`. Logs, metrics and traces are exported only when a target is configured.

| Setting | Default | Description |
|---------|---------|-------------|
| `ConnectionStrings:seq` | not set | Seq server URL, for example `http://seq:5341`; exports logs and traces to Seq |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | not set | OpenTelemetry (OTLP) endpoint for logs, metrics and traces |

See [Monitoring](monitoring.md) for details.

---

## Environment Variables

Any setting can be overridden by an environment variable using the ASP.NET Core `__` separator:

| Setting | Environment variable |
|---------|---------------------|
| `HomeBlaze:RootConfigFile` | `HomeBlaze__RootConfigFile` |
| `HomeBlaze:SeedDirectory` | `HomeBlaze__SeedDirectory` |
| `McpServer:Enabled` | `McpServer__Enabled` |
| `Authentication:Database` | `Authentication__Database` |
| `Authentication:ForwardedHeadersKnownNetworks` | `Authentication__ForwardedHeadersKnownNetworks__0` (and `__1`, ...) |
| `Authentication:ForwardedHeadersKnownProxies` | `Authentication__ForwardedHeadersKnownProxies__0` (and `__1`, ...) |
| `Authentication:AutoSignIn` | `Authentication__AutoSignIn` |
| `ConnectionStrings:seq` | `ConnectionStrings__seq` |
| `Logging:LogLevel:Default` | `Logging__LogLevel__Default` |

`OTEL_EXPORTER_OTLP_ENDPOINT` is already an environment variable name.

---

## Environments

HomeBlaze uses the standard `ASPNETCORE_ENVIRONMENT` variable (`Development`, `Staging`, `Production`). The environment selects which `appsettings.{Environment}.json` is layered on top of `appsettings.json`.

Built-in defaults that differ by environment:

| Setting | Development | Production |
|---------|-------------|------------|
| `McpServer:Enabled` | `true` | `false` |
| HTTPS redirection | disabled | enabled |
| HSTS | disabled | enabled |
| Exception handler | developer exception page | `/Error` |
