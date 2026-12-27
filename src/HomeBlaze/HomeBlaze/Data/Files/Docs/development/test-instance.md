---
title: Running a Test Instance
navTitle: Test Instance
---

# Running a Test Instance

Start HomeBlaze with a data folder of its own to try a change without touching the demo data of the repository. Both ways below sign every visitor in as `admin` and open `/mcp` without a key, see [Automatic Sign-In](../administration/configuration.md#automatic-sign-in). Never do this with a real installation or its data folder.

Use a free port and an absolute path outside the repository for `<data>`. The first start creates the folder and fills it from the seed directory.

## From Source

The launch profile sets the automatic sign-in, and Development enables `/mcp`:

```bash
HomeBlaze__RootConfigFile=<data>/Root.json HomeBlaze__SeedDirectory=Seed dotnet run --project src/HomeBlaze/HomeBlaze -- --urls http://localhost:<port>
```

## As a Release Build

Use this when other devices in the network open the instance. Start it in its own folder, where nothing is set for you:

```bash
dotnet publish src/HomeBlaze/HomeBlaze -c Release -o <publish>
cd <publish>
Authentication__AutoSignIn=admin McpServer__Enabled=true HomeBlaze__RootConfigFile=<data>/Root.json HomeBlaze__SeedDirectory=Seed ./HomeBlaze --urls http://<ip>:<port>
```

## Signing In

- Open the instance as `localhost` or by IP address. Any other host name shows the sign-in dialog.
- To see the sign-in dialog, sign out, or start without the setting. From source, add `--Authentication:AutoSignIn=` after `--urls ...`, as the launch profile overrides an environment variable. On a data folder that already started with the setting nobody knows the password of `admin`, so run it once with `--reset-admin` first, or use a new folder.
- A browser keeps one session per host whatever the port, so opening a second instance on the same host signs the first one out.
