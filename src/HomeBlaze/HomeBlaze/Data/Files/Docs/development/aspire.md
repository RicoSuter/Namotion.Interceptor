---
title: Aspire Development Environment
navTitle: Aspire
---

# Aspire Development Environment

The Aspire AppHost `HomeBlaze.AppHost` starts HomeBlaze from source together with Seq, and shows the logs, metrics, traces and health of both in the Aspire dashboard.

## Prerequisites

- .NET 10 SDK
- Docker Desktop, or Docker Engine. Aspire also supports Podman (`ASPIRE_CONTAINER_RUNTIME=podman`).
- A trusted HTTPS development certificate: `dotnet dev-certs https --trust`. On Linux, also add the certificate folder to `SSL_CERT_DIR` as described in the [ASP.NET Core documentation](https://learn.microsoft.com/aspnet/core/security/enforcing-ssl).

## Running

```bash
dotnet run --project src/HomeBlaze/HomeBlaze.AppHost
```

Or start `HomeBlaze.AppHost` with F5 in the IDE. `dotnet run` uses the first launch profile, `https`, and hands over to the Aspire CLI. The console prints a login link for the dashboard at https://localhost:17245. The `http` profile runs without HTTPS and can be selected in the IDE.

Stop the AppHost with Ctrl+C in its console. Killing the `dotnet run` process does not stop it.

## Resources

| Resource | Description | Address |
|----------|-------------|---------|
| `homeblaze` | HomeBlaze from source, with the development data folder `src/HomeBlaze/HomeBlaze/Data` | http://localhost:5192 |
| `seq` | Seq log server, receives the logs and traces of HomeBlaze | URL shown in the dashboard |

The dashboard shows the health of HomeBlaze from its `/health` endpoint. HomeBlaze runs in the `Development` environment, so its MCP server at `/mcp` is enabled. The AppHost starts it with its launch profile, which signs every visitor in as `admin` and opens `/mcp` without a key, see [Automatic Sign-In](../administration/configuration.md#automatic-sign-in).

The `.mcp.json` (Claude Code) and `.codex/config.toml` (Codex) of the repository connect to `https://localhost:7298/mcp`, the address of HomeBlaze when you start it directly with its own `https` launch profile, `dotnet run --project src/HomeBlaze/HomeBlaze --launch-profile https`, which is not the `https` profile of the AppHost. They send the key from the environment variable `HOMEBLAZE_MCP_KEY`, so that it is never committed. With that launch profile no key is needed: Claude Code connects without the variable, and Codex needs it set to an empty value, because `mcp-remote` sends the name of an unset variable as the key.

Without the automatic sign-in, create the key, set the variable on your machine to the key alone, without `Bearer`, and restart the client. Set it again after you create a new key or delete the authentication database. Without the variable or with a wrong key, the client cannot connect.

Node does not trust the ASP.NET development certificate, so export it once with `dotnet dev-certs https --export-path ~/.aspnet/https/aspnetcore-localhost.pem --format PEM`; both files point `NODE_EXTRA_CA_CERTS` at that file, which keeps certificate checking on.

## Persistent containers

Both launch profiles set `AppHost__PersistentContainers` to `true`. The `seq` container then keeps running after the AppHost stops and is reused on the next start, so a restart does not wait for it. Without the setting, the container belongs to the AppHost session and is removed when it stops.

To use a session container, set `AppHost__PersistentContainers` to `false` in `src/HomeBlaze/HomeBlaze.AppHost/Properties/launchSettings.json` for that run.

To start fresh, remove the container, whose name starts with `seq-`:

```bash
docker ps -a --filter name=seq-
docker rm -f <container name>
```

The data of Seq is kept in a volume and survives removing the container.
