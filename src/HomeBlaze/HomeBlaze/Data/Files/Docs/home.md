---
title: HomeBlaze Documentation
navTitle: Home
---

# HomeBlaze Documentation

HomeBlaze turns your home, or anything else with devices and data, into one live model that you and your AI can read and build on.

The model is made of live objects, which we call **subjects**. A lamp, a page, an automation and an AI agent are all subjects, with values you can watch and operations you can run. Nothing in it assumes a house, so a workshop or a greenhouse fits as well.

- **Pages** are Markdown files with live values and widgets in them. The page that shows a device can also explain it, so your dashboard and your wiki are the same thing. See [Markdown Pages](administration/pages.md).
- **Devices** are C# classes, and one class is enough for a device. Pages, history, automations and agents can all use it from there. See [Building Subjects](development/building-subjects.md).
- **AI agents** work on the same model as you. Some run inside HomeBlaze, and any other agent can connect over MCP. The built-in ones only read until you allow more. See [AI Agents](administration/ai-agents.md).

New here? [Install HomeBlaze](administration/installation.md), then read the [Concepts](concepts.md). If something is unclear or missing, [tell us](https://github.com/RicoSuter/Namotion.Interceptor/issues).

## Documentation Sections

### Concepts

A 5-minute overview of HomeBlaze: subjects, the object graph, properties, storage, and APIs. Start here if you're new.

- [Concepts](concepts.md): Core ideas and mental model

### Glossary

Terms and concepts used throughout HomeBlaze.

- [Glossary](glossary.md): Alphabetical reference with links to deeper coverage

### Administration

Setup, deployment, and runtime configuration for operators and administrators.

- [Installation](administration/installation.md): Docker hosting, data folder and running from source
- [Configuration](administration/configuration.md): Application settings (data folder, logging, MCP server, telemetry)
- [Subjects, Storage & Files](administration/subjects.md): Creating and editing subjects, `Root.json`, file layout
- [Markdown Pages](administration/pages.md): Interactive pages with live expressions and widget blocks
- [Widgets](administration/widgets/overview.md): Every widget for markdown pages, each with a page of its own
- [Page Errors](administration/page-errors.md): Every error message of a markdown page with its cause and its fix
- [Paths](administration/paths.md): Path syntax for referencing subjects
- [Monitoring](administration/monitoring.md): Health endpoints, OpenTelemetry and Seq
- [OPC UA](administration/opc-ua.md): OPC UA client and server subjects, their certificates and how to trust a peer
- [AI Agents](administration/ai-agents.md): Built-in agents on a Claude subscription or the Anthropic API: triggers, chat, memory and permissions
- [Authorization](administration/authorization.md): Signing in, users and the roles that decide what people, agents, automations and MCP clients may read, change, run and read the history of
- [Automations](administration/automation.md): Rules on property conditions and events with named states, their page and their editor
- [Plugins](architecture/design/plugins.md): Loading plugin packages with plugin provider subjects
- [Version and Updates](administration/updates.md): Running version, build and update check

### Development

Guides for building custom subjects, plugins, and UI components.

- [Building Subjects](development/building-subjects.md): Creating custom subject types
- [Configurable Subjects](development/configurable-subject.md): Subject serialization and persistence
- [Subject Discovery](development/subject-discovery.md): Finding devices on the network for the Discover page of the create dialog
- [Notifications](development/notifications.md): Notification channel interface
- [Working in a Fork](development/contributing.md): Build your own device with an agent, run it as a plugin and keep, share or contribute it
- [Test Instance](development/test-instance.md): Running HomeBlaze with its own data folder to try a change
- [Aspire](development/aspire.md): Development environment with Seq
- [Testing the AI Agents](development/testing-ai-agents.md): Fakes and the opt-in integration tests of the AI agents

### Devices

Per-device documentation and setup guides.

- [Ecowitt](devices/Ecowitt.md): Ecowitt weather station gateways (GW1000/GW2000 family)
- [FRITZ!Box](devices/FritzBox.md): AVM FRITZ!Box routers over the local TR-064 interface, with clients and presence, mesh access points, internet connection and WLANs
- [GPIO](devices/Gpio.md): Raspberry Pi / Linux GPIO with optional MCP3008 and ADS1115 ADCs
- [Hyundai Bluelink](devices/Bluelink.md): Hyundai electric vehicles in Europe, with charging and climate commands
- [Luxtronik](devices/Luxtronik.md): Luxtronik 2.1 heat pumps (Alpha Innotec, Novelan) via the Smart Home Interface, read only
- [myStrom](devices/MyStrom.md): myStrom WiFi switches with power metering
- [Nuki](devices/Nuki.md): Nuki smart locks, Smart Doors and Openers through the local bridge HTTP API
- [NUT](devices/Nut.md): UPS through a Network UPS Tools server: battery, runtime, power and status, read only
- [Pushover](devices/Pushover.md): Push notifications to phones and desktops, one target per user or group key
- [Philips Hue](devices/PhilipsHue.md): Hue Bridge: lights, rooms, motion and button sensors
- [RTSP Camera](devices/RtspCamera.md): IP cameras that send H.264 video over RTSP, such as Tapo: live video, pictures, pan, tilt and zoom, and motion
- [Shelly](devices/Shelly.md): Shelly Gen2+ devices via the RPC API
- [Shelly BLU](devices/ShellyBlu.md): Shelly BLU buttons over Bluetooth LE, relayed by Shelly devices
- [Sonos](devices/Sonos.md): Sonos households over the local UPnP API: rooms with their satellites, groups, playback, favorites and live events
- [SunSpec](devices/SunSpec.md): SunSpec inverters, meters and batteries (SolarEdge and others) via Modbus TCP, read only
- [Tesla](devices/Tesla.md): Tesla vehicles through the Owner API, read only and without waking the vehicle
- [UniFi](devices/UniFi.md): UniFi OS consoles through the official Network API with an API key: devices, clients with presence, networks and Wi-Fi networks
- [Wallbox](devices/Wallbox.md): Wallbox EV chargers via the cloud API
- [Z-Wave](devices/ZWave.md): Z-Wave networks on a USB stick or a network bridge: switches, dimmers, shutters, meters, sensors, alarms and buttons

### Architecture

System architecture, scaling stages and design decisions. Start here to understand how HomeBlaze works as a system. The overview describes the target architecture, including a topology of several instances that share one Unified Namespace. The implementation state says which parts of it exist.

- [Architecture Overview](architecture/overview.md): Arc42 system architecture
- [Runtime Scenarios](architecture/runtime-scenarios.md): Step-by-step system flows
- [Implementation State](architecture/state.md): What is implemented vs. planned
- [Project Structure](architecture/project-structure.md): .NET project layout and dependencies
- [Design Documents](architecture/design/): Detailed designs for individual building blocks
- [Architecture Decisions](architecture/decisions/): ADRs for significant design choices

### Plans

Working design documents for features not yet implemented. During implementation, the relevant content migrates into [design documents](architecture/design/) and [architecture decisions](architecture/decisions/). Completed plans are removed. [Implementation State](architecture/state.md) tracks overall status.

- [Dynamic Subject Proxying](plans/dynamic-subject-proxying.md): WebSocket sync with dynamic proxy subjects
