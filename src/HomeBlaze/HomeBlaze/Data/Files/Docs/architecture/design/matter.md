---
title: Matter Integration
navTitle: Matter
status: Implemented
---

# Matter Integration Design

The decisions behind the [Matter integration](../../devices/Matter.md): why it is built as it is and which alternatives were not taken.

## Generated subjects instead of a connector

Matter's data model is standardized, so subjects generated from it cover every cluster, and the device classes map them to the HomeBlaze interfaces. A connector that maps attributes to properties of any subject, like the Modbus connector, pays off when users model their own subjects; here its only user would be the generated code.

## Raw attributes are state by rule

The device classes expose the HomeBlaze interfaces as `[Derived]` `[State]` properties in HomeBlaze units, computed from the generated cluster subjects. The generated cluster subjects hold every Matter attribute as a tracked property, and most of them are state by rule: a type rule, a list of excluded clusters with included exceptions and a short list of excluded attributes in the generator decide it (see [Matter attributes](../../devices/Matter.md#matter-attributes)).

- Alternatives: (A) raw properties with `[State]` as well as the device values, which records a value that a class maps twice, under the raw path and the device path; (B) only raw cluster subjects, with the HomeBlaze interfaces on the cluster subjects, which spreads one device over several subjects and makes a device appear once per cluster; (C) device classes only, with raw properties without `[State]`, which hides every value no class maps from the property panel, agents and history. A is chosen, as values without a class, such as the readings of a pump or the setpoint limits of a thermostat, are otherwise visible nowhere. It closes issue #1060.
- Duplicates: `[State]` is fixed per generated property, but whether a class maps an attribute depends on the endpoint: excluding the temperature of Temperature Measurement would hide a refrigerator cabinet's temperature. So only attributes that a class maps on every endpoint that has them are excluded: the identity of the node and of bridged devices, and the values of the battery and the meter (see [Capabilities as child subjects](#capabilities-as-child-subjects)). Values that device classes map on some endpoints only, such as on and off, levels, colors and measurements, are recorded twice, at the raw path and at the device: the extra history rows are accepted, so that no endpoint without a class loses a value.
- Not state: byte strings hold keys, certificates and IDs; security and commissioning are administration, as in the denied operations; diagnostic counters change without being reported, so their values are stale between reads; the endpoint tree already shows the Descriptor.
- Derived rather than set: the interceptor recalculates a derived property when any property its getter read changes, also on another subject and also when the `Clusters` dictionary is replaced. Applying a raw value is therefore the only write, and clearing raw values while a device is unavailable empties the device values without further code. A device that set its own properties from each cluster update would need a second write path that must be kept in step.

## Capabilities as child subjects

The battery and the meter are child subjects (`Battery` and `Meter`) of the node or device of their clusters' endpoint, as the Z-Wave battery and meters are, and derive their values from those clusters.

- Alternatives: the interfaces on each device class, which would need a class for every combination of device type, battery and meter kind, as interfaces are static, and would show empty battery values on a mains-powered sensor; the interfaces on the cluster subjects, which would title the values by cluster and make a device appear once per cluster.
- Placement: on the cluster's own endpoint, so every battery appears exactly once, also on a bridged device or a part. A Power Source EndpointList is not used: revision 1 clusters, such as the one of an Eve door sensor, do not report it.
- Battery: by the Battery feature in the FeatureMap of Power Source, read from the node's data, as the momentary switch rule reads the FeatureMap of the Switch cluster, and evaluated again at each node update, so the battery stays while the device is not connected and appears once a node update brings a FeatureMap that has the feature.
- Meter kind: Power Topology only names the measured endpoints, and a plug and a light report the same topology, so the device types of those endpoints decide. The types that do not consume power themselves are defined by role (load controls, metering and utility, sources that can feed power in, infrastructure), and every other type consumes, also one HomeBlaze does not know. A test fails when a new data model brings a type that is in neither the list of the code nor the test's list of consuming types, so each new type gets a deliberate choice.
- Exclusions: as the children show their values on every endpoint that has the clusters, the raw values are not state, so history records them once. The meter shows the RMS voltage and current where the device reports them, else Voltage and ActiveCurrent. These two stay state but are not recorded, since beside the RMS values they can differ from them: ActiveCurrent is the in-phase current, smaller than the RMS current at a power factor below 1, and negative on export.

## One light class per Matter light device type

Each Matter light device type (On/Off, Dimmable, Color Temperature and Extended Color Light) has its own class, each adding to the one before it.

- Why: a light offers only the values and operations its type can have, so an on/off light shows no brightness and no brightness operation; one class with every light interface would show empty values and operations that always fail on most lights.

## Thermostat abstraction

`IThermostat` has a heating and a cooling setpoint, a mode and a running state, and inherits the temperature from `ITemperatureSensor`. `MatterThermostat` shows the setpoints in effect, so they follow the Occupancy of the thermostat, and writes the same one.

- Two setpoints: one target temperature cannot express heat-cool mode, in which the thermostat heats below one setpoint and cools above the other.
- `HeatCool` rather than `Auto`: many thermostats use auto for following a schedule. Matter's Auto is `HeatCool` and Home Assistant's heat_cool.
- One class: a setpoint the thermostat cannot have stays empty and its operation is disabled, so one class covers every combination of features. A mode it cannot have reports that it is not supported, as the operation dialog cannot leave out single values of an enum.
- `Other` stays a mode: an empty mode would read as unknown while the thermostat runs fan only, dry or sleep; the raw SystemMode tells which.
- No limit check in HomeBlaze: the thermostat knows its limits and deadband and rejects what it cannot take. Limits, presets, schedules and the fan stay in the raw cluster until a consumer needs them.
- The raw Thermostat values stay state and are recorded at both paths: a room air conditioner has the Thermostat cluster too but no class that maps it, and only one of the occupied and unoccupied setpoints is in effect.

## Endpoint tree

A node's endpoints become devices and parts by the server's endpoint parents: endpoint 0 is the node, an Aggregator that is not also a Bridged Node only groups and is skipped, a Bridged Node is a device named by its Bridged Device Basic Information, and the children of a device are its parts, which take the identity of the bridged device they belong to. matterjs-server sends the endpoint parents in every node since schema version 14, the oldest HomeBlaze supports, and derives them from the Descriptor PartsLists of all endpoints together. An endpoint whose parent the server does not know yet has no parent entry and is a top-level device until a node update places it. Parents that form a cycle, also an endpoint that is its own parent, are malformed: the node is logged and left out, also when a node update brings them, until an update can be read, and the other nodes still show. The device class follows the endpoint's device types with a fixed priority, and a device whose types or parent change is replaced.

- Alternatives: a flat list of endpoints, which splits a bridged multi-sensor into unrelated sensors and shows aggregators as devices; the PartsList alone, which lists every descendant, not only children; deriving the parents from the PartsLists in HomeBlaze as a fallback, which only a server older than schema version 14 would need.

## Brightness while a light is off

A dimmable light's `Brightness` is its CurrentLevel also while it is off, which is the level it turns on at, and `IsOn` says whether it is on, as `IBrightnessState` describes it. Philips Hue lights report brightness the same way.

- Why: Matter keeps CurrentLevel while a light is off with On/Off, so reporting 0 would need a second rule that hides a value the light holds, and turning the light on would show its brightness jump from 0.
- Alternatives: 0 while off, which loses the level the light turns on at.

Setting the color temperature or color of a light that is off applies it too (ExecuteIfOff), so the light shows it at the next turn-on, as brightness is the level it turns on at. Without ExecuteIfOff, a light ignores a color command while it is off unless its Options attribute says otherwise.

## Generated operations with deny and confirm lists

Commands become operations of their cluster subject, so devices without a HomeBlaze class stay controllable from the user interface and by agents. A command is an operation when it answers with a status and its fields can be entered in the operation dialog; small integers are entered as plain numbers and checked against their range, times as date and time and durations with a unit; a value that its Matter type cannot hold, such as a fraction of a second, is refused naming the field. Commands that answer with a response are not operations, because the dialog cannot show the response. A deny list removes the commands that administer the device, the fabric, access, keys, certificates, PINs or the network. A command requires a person's confirmation, which also keeps agents from it, when it unlocks, opens, disables a safety or parental protection, or starts something hazardous: every command the specification marks as timed, such as unlocking or moving a closure (a door, gate, garage door or window), unless it only makes the device safer, such as locking, and a confirm list of the others, such as opening a valve, suppressing an alarm or running an action a bridge defines, which is opaque and can open things. Window coverings stay unconfirmed, like the roller shutters of other integrations. A snapshot test lists every generated operation with its confirmation, so a new data model shows each new operation in review.

- Alternatives: no generated operations, which leaves unmapped devices unusable without code; operations for every command, which would let agents decommission devices or change door lock codes; an allow list, which would have to grow with every new device type; a confirm list without the timed rule, which would miss a new timed command, although the specification requires timed invokes exactly for commands where an unintended invoke is dangerous.

## Keys are Matter IDs, manufacturer clusters skipped

Nodes, devices and clusters are keyed by their Matter IDs in the protocol's types: node IDs as `ulong`, because operational node IDs use the full 64-bit range, endpoint numbers as `ushort` and clusters by their full 32-bit ID. Clusters that a manufacturer defines have no generated subject and are not shown in this version (issue #1061); their IDs, which carry the vendor ID in the upper bits, fit the key type, so they can be added later without changing paths.

## One storage folder per subject

Each container of the Matter controller keeps its data in its own folder under `data/Matter`: the server's is `data/Matter/Server` and the Thread border router's `data/Matter/Thread`.

- Why: one folder per subject; each container mounts only its own folder, so the Matter server cannot reach the border router's keys.
- Alternatives: (A) `data/Matter` for the server, with sibling containers in folders like `data/Thread` beside it, which spreads one subject over several top-level folders; (B) nested folders, which would put the other containers' files inside the server's mount.

## No discovery and no setup component

There is one controller per installation, created with the default socket, and a Matter device cannot be added without its pairing code anyway. Discovering commissionable devices would show devices that still need their code, so the integration offers commissioning with a code instead.

## A Matter page beside the generic subject browser

The controller has a page with the nodes and their devices, the Add device panel and the credentials, while nodes, devices and clusters keep the generic interface-driven display, their values and their operations in the subject browser, which the page links to with **Show values**.

- Alternatives: only a widget and the generic browser, which has no guided commissioning; a page per node, which needs a page component for generated classes; a table of the values of a selected cluster on the page, which repeats the property panel now that the attributes are state (see [Raw attributes are state by rule](#raw-attributes-are-state-by-rule)) and needs its own formatting of every value type. The table also showed the attributes that are not state; that HomeBlaze no longer shows them is accepted.

## One button that checks the code and adds the device

**Add device** decodes the code, shows what it reveals, checks the prerequisites and starts commissioning in one step, and stops with the reason when a prerequisite is missing.

- Alternatives: decoding while the code is typed, which sends a request per change and has to drop answers that arrive after a newer code; a separate Check button, which costs a click on the common path, where the information matters mostly when something is missing.

## Commissioning stays an operation, credentials stay on the page

The controller keeps its **Commission device** operation, so the subject browser and agents can add a device with a code a person hands them. Wi-Fi credentials and the Thread dataset are set only on the page, never through an operation, so a password never passes the generic operation dialog or an agent.

- Alternatives: commissioning only on the page, which removes the agent path a person can still choose; credentials as operations, which would offer them to agents and pass the password through the generic operation dialog.

## Cancel stops waiting

Leaving the page stops the wait as Cancel does, and the controller tracks a canceled attempt as [Adding devices](../../devices/Matter.md#adding-devices) describes, also after leaving the page. The commissioned node is found by the node ID that commissioning returns, so it is marked and opened when its `node_added` event arrives, before or after the answer. Only canceled requests count: an attempt that another caller, such as a second browser tab or an agent, still waits for reports its own failures to that caller.

- Alternatives: no Cancel, which leaves the panel waiting for up to 3 minutes; hiding the node that appears after a cancel, which would hide a device the fabric now holds; blocking new attempts until the canceled one ends, which holds back a new code for a different device for up to 3 minutes.

## The border router's dataset wins, in an entry of its own

The border router is checked only while the Matter connection lasts: its checks start with the connection, use the URLs that were saved last (see [Controller](../../devices/Matter.md#controller)), and end with it, so a border router is never checked against a server of another configuration. Whether a dataset can be set by hand and which entry commissioning names also follow the URL of the connection, not a URL that was changed without saving. HomeBlaze stores the border router's dataset in its own entry, once per connection and when its hash changes, and keeps only the hash. While the connection uses a border router, a dataset set by hand is rejected.

- Why an entry of its own: the default entry can hold the only copy of the keys of another program's network, so a mistake can at worst add a network, never replace one.
- Alternatives: the default entry, which commissioning uses without naming one but which replaces another network; checks that keep running while the server is disconnected, which can show a state that nothing uses and need their own pairing with each connection; reading the URLs when they are needed, which can pair a border router with the wrong server; removing old entries, which can delete keys that devices still use.

## A network is created only where none is known

HomeBlaze creates a network only when neither the border router nor the Matter server has one, and asks the server directly before. The border router writes only if it has no network (`If-None-Match: *`), so of two controllers one creates the network and the other uses it. HomeBlaze turns on only a network that it created: it remembers the requested PAN ID in memory before it asks the border router, takes the first network with that PAN ID as its own, and turns it on in later checks, also of later connections, until it has seen it on once. So a lost answer or an interrupted check still leads to a network that is on, while another network, also one on another border router after the URL changed, stays off.

- Alternatives: creating one also when the server has a dataset, as Home Assistant can, which here would leave your devices behind, because the Matter server never returns its dataset; turning on every network, which overrides someone who turned Thread off on purpose; remembering the created network on disk, which would turn it on again after someone turned it off while HomeBlaze was stopped.

## The REST API listens on a Unix socket

The border router's REST API listens only on a socket in `data/Matter/Thread`, which only root can open, as the Matter server's WebSocket does in `data/Matter/Server`.

- Alternatives: `127.0.0.1`, which the HomeBlaze container cannot reach and which a website in a browser on the host may read; the gateway address of a Docker network, which needs a free subnet and which other containers may reach; a published port, which gives the LAN the keys.

## No IPv4 firewall rules

The compose file replaces the image's `iptables` command with `/bin/false` before it starts, so the image adds no IPv4 rules to the host, and keeps `ip6tables`, which its Thread filter needs. The image's scripts call `iptables` by that name only and go on when it fails. At each start, the service checks that `iptables` fails, that `ip6tables` works, and that the image's `otbr-agent` scripts call no other IPv4 command, such as `iptables-nft` or `iptables-legacy`, do not turn on `set -e` or `errexit` (also as a flag of their first line), and keep the Thread filter in `ip6tables`: an image that uses the nftables backend (`/usr/share/otbr/nftables-backend` holds `1`, or `OTBR_NFTABLES=1`) drops that filter, so it is refused too. When a check fails, the service exits with a log line that says why, and Docker restarts it again and again with a growing delay, repeating the line; see `docker compose --profile thread logs thread`. The remedy is in [Troubleshooting](../../devices/Matter.md#troubleshooting). The image's rules accept all forwarded IPv4 traffic to and from the LAN interface. Docker 29 drops traffic from the LAN to its protected bridge networks before these rules, but the rules get past the deny policy of forwarded traffic for every other interface, such as VPNs, virtual machines and further network cards. They exist for IPv4 access of Thread devices (NAT64), which Matter does not need and which does not work without them. The image version is pinned, and replacing it needs the same check again.

- Alternatives: `OTBR_NFTABLES=1`, which still adds both rules and loses the Thread filter; macvlan, which keeps everything off the host but needs free LAN addresses and the Matter server on that network, and could not be tested.

## The border router runs only with compose

The Aspire AppHost does not start a border router. It would need a stick, change the host's firewall and announce routes on the LAN each time the AppHost starts, also on a developer's computer. For development, set the controller's URL to any border router you already run.

- Alternatives: an AppHost option as for the Matter server, which needs no stick and changes neither firewall nor routes.

## HomeBlaze does not flash sticks

Flash the stick with the web flasher or the command line.

- Why: flashing needs the stick and control over the border router's container, close to control over the host, which HomeBlaze, reachable over MCP and without a login, should not have.
- Alternatives: an operation that stops the border router and flashes the stick; a separate flashing service, which still needs the stick and a way to be started from HomeBlaze.
