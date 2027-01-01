---
title: Implementation State
navTitle: State
---

# HomeBlaze Implementation State

Tracks the implementation status of building blocks described in [Architecture Overview](overview.md).

## Core

| Building Block | Status | Notes |
|---|---|---|
| Subject graph + registry | Implemented | Namotion.Interceptor core |
| Property change tracking | Implemented | Including derived properties |
| Source generation | Implemented | `[InterceptorSubject]` + partial properties |

## Connectors

| Building Block | Status | Notes |
|---|---|---|
| WebSocket sync (SubjectUpdate) | Implemented | Including Welcome/Hello, structural sync |
| OPC UA client/server (core) | Implemented | `Namotion.Interceptor.OpcUa` |
| OPC UA server subject (HomeBlaze) | Implemented | `HomeBlaze.OpcUa` |
| OPC UA client subject (HomeBlaze) | Implemented | `HomeBlaze.OpcUa`, discovers the nodes of the server. See [OPC UA](../administration/opc-ua.md) |
| MQTT client/server (core) | Implemented | `Namotion.Interceptor.Mqtt` |
| MQTT server subject (HomeBlaze) | Planned | |

## Knowledge Graph Extensions

| Building Block | Status | Notes |
|---|---|---|
| Operations (`[Operation]`/`[Query]`) | Implemented | Metadata migrated to registry attributes (`MethodMetadata`). Discoverable and invocable via registry for all interceptor applications |
| Cross-instance operation proxying (RPC) | Planned | WebSocket message types 5-6 |
| Time-series history | Implemented | InMemory and SQLite stores, cross-store merger, chart, and `get_property_history`; TimescaleDB planned |
| Document store | Planned | Documents as subjects |
| Dynamic metadata / annotations | Partial | Metadata of folders, subjects and properties in `.metadata.json` files, with notes, links, tags and their search; annotations planned, see [Metadata](design/metadata.md) |

## Events and Health

| Building Block | Status | Notes |
|---|---|---|
| Event bus (`IEventBus`) | Implemented | Relays the events of all subjects as `SubjectEvent`, see [Messages](design/messages.md) |
| Domain events (`IEvent`) | Implemented | Subjects publish them by implementing `IObservable<T>`; the Host system keeps the recent ones, see [Monitoring](../administration/monitoring.md#recent-events) |
| Commands (`ICommand`) | Planned | Abstraction defined |
| Health check interface | Planned | Uniform health reporting for any subject. See [Observability](design/observability.md) |
| Cross-instance event propagation | Planned | Events currently in-process only. See [Messages](design/messages.md) |

## AI Integration

| Building Block | Status | Notes |
|---|---|---|
| MCP server (core tools) | Implemented | `Namotion.Interceptor.Mcp`: `browse`, `search`, `get_property`, `set_property`, `list_types` |
| MCP server (HomeBlaze extensions) | Implemented | Subject enrichment, type discovery, `list_methods`, `invoke_query`, `invoke_operation` via `McpServerConfiguration` extension points |
| Built-in agents | Implemented | `LlmAgent` on a provider subject: `ClaudeCliProvider` (Claude subscription through the local CLI), `AnthropicProvider` (API key) or `OpenAiProvider` (OpenAI, Azure or a local OpenAI-compatible server), with triggers, chat, memory, per-agent tool permissions and per-agent roles. See [AI Agents](../administration/ai-agents.md), [Authorization](../administration/authorization.md#agents) and [AI Integration](design/ai.md) |

## Automation

| Building Block | Status | Notes |
|---|---|---|
| Automations | Implemented | `HomeBlaze.Automation` with rules on property conditions and events, named states, dry runs, Test now and a checkpoint, and `HomeBlaze.Automation.Components` with the page, the widget and the editor. See [Automations](../administration/automation.md) |
| Virtual and HTTP subjects | Implemented | `HomeBlaze.Virtual` with expression, binding and JSON properties and `HomeBlaze.Virtual.Components` with the editor. See [Virtual Subjects](../administration/virtual-subjects.md) and [HTTP Subjects](../administration/http-subjects.md) |
| Authorization of automations | Implemented | Each automation runs with its own `Roles`, none by default, checked before each action and when the editor saves. See [Automations](../administration/automation.md#authorization) |

## Platform

| Building Block | Status | Notes |
|---|---|---|
| Plugin system (build-time NuGet) | Implemented | Standard package references |
| Plugin system (runtime loading) | Implemented | Plugin provider subjects load NuGet packages at runtime. See [Plugin System](design/plugins.md) |
| Blazor operator UI | Implemented | Subject browser, dashboards, editors |
| Multi-instance topology | Partial | The WebSocket connector is implemented in `Namotion.Interceptor.WebSocket`; HomeBlaze subjects that connect satellites to a central instance are planned |
| High availability (active-standby) | Planned | Failover with fencing |
| Authorization | Implemented | Sign-in, users, and roles that decide what people, agents, automations and MCP clients may read, change, run and read the history of. See [Authorization](../administration/authorization.md) |
| Observability (OpenTelemetry, health endpoints) | Implemented | OTLP export, optional Seq, `/health` and `/alive`. See [Monitoring](../administration/monitoring.md) |
| Observability (HomeBlaze metrics and traces) | Planned | See [Observability](design/observability.md) |
| Observability (health subjects) | Planned | |
| Container image | Implemented | amd64 and arm64 images on GitHub Container Registry. See [Installation](../administration/installation.md#docker) |
| Storage layer | Implemented | `IStorageContainer` + `FluentStorageContainer` (filesystem, in-memory). Shared/cloud backends planned. See [Storage](design/storage.md) |
| Deployment (UI scaling, multi-primary) | Planned | Bidirectional WebSocket sync between peer UNS instances. See [Deployment](design/deployment.md) |
| Scalability optimizations | Planned | Centralized path cache, registry indexing, Welcome compression. See [Scalability](design/scalability.md) |
| Resilience hardening | Planned | Write durability, split-brain, graceful degradation. See [Resilience](design/resilience.md) |
| Upgrade and migration | Planned | Config migration, backward compatibility, rolling upgrades. See [Upgrade and Migration](design/upgrade-and-migration.md) |
| System testing | Planned | Topology-level testing and chaos injection. See [System Testing](design/testing.md) |
| Audit trail | Planned | Change attribution |
| Alarms / events | Planned | |
