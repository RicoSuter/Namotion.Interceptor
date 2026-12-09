---
title: Events and Commands (Messages)
navTitle: Messages
status: Partial
---

# Events and Commands (Messages)

## Overview [Partial]

HomeBlaze includes a pub/sub messaging system for domain events and commands. This is separate from property change tracking. Property changes flow through the interceptor pipeline, while events represent discrete occurrences that subjects want to announce to other parts of the system.

The event bus (`IEventBus`) is implemented: it relays the events of every subject in the object graph as one stream, and the [recent event log](../../administration/monitoring.md#recent-events) of the Host system is its first consumer. Commands, cross-instance events and event persistence are still planned.

## Architecture

### Two Subscription Levels

Events can be consumed at two levels:

```
┌──────────────────────────────────────────────────────┐
│  System-wide: IEventBus (IObservable<SubjectEvent>)  │
│  Relays all subject event streams as one stream      │
│  Each item carries the source subject and the event  │
└──────────────────────┬───────────────────────────────┘
                       │ relays
         ┌─────────────┼──────────────┐
         │             │              │
    ┌────▼──────┐  ┌───▼───────┐ ┌────▼──────┐
    │ Subject   │  │  Subject  │ │ Subject   │
    │IObservable│  │IObservable│ │IObservable│
    │<SwitchEvt>│  │<TempAlert>│ │<DoorEvt>  │
    └───────────┘  └───────────┘ └───────────┘
```

**Direct subscription**: subscribe to a specific subject's event stream. A subject declares which events it produces by implementing `IObservable<TEvent>` (standard Rx). This serves as both the static type declaration (discoverable via registry) and the subscription endpoint. Only the subject controls when events are pushed, external code can subscribe but not publish.

**Event bus**: `IEventBus` relays the event streams of all subjects as a single system-wide `IObservable<SubjectEvent>`. Subscribers can filter by event type or source using standard Rx operators. Useful for system-wide monitoring, logging, AI agents watching for patterns across subjects, or the alarms system.

### Message Types [Implemented]

All messages implement `IMessage` (marker interface). Two categories:

| Type | Interface | Semantics | Example |
|------|-----------|-----------|---------|
| Event | `IEvent` | Something that happened (past tense). Includes `Timestamp` | A switch turned on, a device disconnected, a threshold was crossed |
| Command | `ICommand` | Request to do something (imperative) | Send a notification, trigger a calibration |

### Subject as Event Source [Implemented]

A subject declares which events it produces by implementing `IObservable<TEvent>`. Internally it uses a private `Subject<T>` (Rx) to push events. External code can only subscribe, not publish.

```csharp
[InterceptorSubject]
public partial class HueBridge : IObservable<SwitchEvent>
{
    private readonly Subject<SwitchEvent> _switchEvents = new();

    // IObservable<SwitchEvent> - external code can subscribe
    public IDisposable Subscribe(IObserver<SwitchEvent> observer)
        => _switchEvents.Subscribe(observer);

    // Only the subject itself can publish
    private void OnLightChanged(string lightId, bool isOn)
    {
        _switchEvents.OnNext(new SwitchEvent
        {
            Timestamp = DateTimeOffset.UtcNow,
            DeviceId = lightId,
            Switch = this,
            IsOn = isOn
        });
    }
}
```

**Why `IObservable<TEvent>`:**
- **Static declaration**: the registry discovers `IObservable<SwitchEvent>` on the subject's interfaces
- **No external publishing**: `IObservable<T>` only exposes `Subscribe`
- **Standard pattern**: System.Reactive is already a dependency
- **Composable**: subscribers get full Rx operators (filtering, throttling, buffering, combining)

**Rule for event sources:** the bus calls `Subscribe` of the subject while the object graph is being changed, so `Subscribe` must not block, must not take a lock that the subject also holds while it changes the graph, and must not publish synchronously. The shipped sources (Rx `Subject<T>`) meet this.

### Event Bus [Implemented]

`IEventBus` relays all subject event streams as a single system-wide observable of `SubjectEvent`, an event together with the subject that published it:

```csharp
public interface IEventBus : IObservable<SubjectEvent>
{
}

public readonly record struct SubjectEvent(IInterceptorSubject Source, IEvent Event);
```

The bus (`EventBus` in `HomeBlaze.Services`) is added to the context as a lifecycle handler. When a subject enters the object graph, it subscribes to every `IObservable<T>` of the subject where `T` implements `IEvent`, and when the subject leaves the graph it disposes these subscriptions. Subjects that are added later are immediately visible on the bus, and no subscription outlives its subject. The bus is read-only: events enter it only through the subjects.

Observers are called on the thread that publishes the event, in the order the source publishes its events, and events of different sources can arrive concurrently. `Where` and `Select` handle that, but a stateful Rx operator such as `Buffer`, `Scan`, `Throttle` or `CombineLatest` expects one call at a time, so call `Synchronize()` before it. An observer must return quickly and must not change the graph or block, because it can be called while the graph is changing. An observer that throws is logged and skipped: the publisher does not see the exception and the other observers still receive the event. An error or completion of a source is not passed on.

### Subscription Examples

```csharp
// Direct: subscribe to one subject's events
var hueBridge = ...; // IObservable<SwitchEvent>
hueBridge.Subscribe(e => HandleSwitchEvent(e));

// Event bus: subscribe to all events system-wide
eventBus.Subscribe(item => LogEvent(item.Source, item.Event));

// Event bus: filter by event type
eventBus
    .Where(item => item.Event is SwitchEvent)
    .Subscribe(item => HandleAnySwitchEvent(item.Source, (SwitchEvent)item.Event));

// Event bus: filter by multiple criteria
eventBus
    .Where(item => item.Event is DeviceEvent deviceEvent && deviceEvent.DeviceId.StartsWith("floor2/"))
    .Subscribe(item => HandleFloor2Event(item.Source, (DeviceEvent)item.Event));
```

### Concrete Events [Implemented]

Events are defined as records inheriting from base types:

```csharp
public abstract record DeviceEvent : IEvent
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string DeviceId { get; init; }
}

public record SwitchEvent : DeviceEvent
{
    public required ISwitchState Switch { get; init; }
    public required bool IsOn { get; init; }
}
```

Plugin authors define their own event records for domain-specific occurrences.

### Why the Bus Carries Events Only

`IMessage` stays the shared base of events and commands, but the bus is typed by `SubjectEvent` rather than `IMessage`. A bus of `IMessage` would carry no source subject, which consumers such as the recent event log need, and it would promise commands that it never delivers. Commands are requests with one handler and an answer, as `[Operation]` methods are today, which a broadcast observable cannot model. Command routing is a later design.

## How Events Relate to Other Systems

| System | Relationship |
|--------|-------------|
| **Property change tracking** | Different mechanism. Property changes are continuous state flowing through the interceptor pipeline. Events are discrete occurrences |
| **Health checks** | Health state transitions publish events via the subject's observable (see [Observability](observability.md)). The health page subscribes for live updates |
| **Alarms** | Alarm state changes (active, acknowledged, cleared) will publish events. Notification channels subscribe and route alerts (see [Alarms](alarms.md)) |
| **AI agents** | Built-in agents can subscribe to specific event types — either directly on subjects or system-wide via the bus |
| **Audit trail** | Events can feed the audit trail (see [Audit](audit.md)) |
| **History** | Events are not stored in the time-series history (which tracks property values). Event history uses a dedicated event store — see below |

## Cross-Instance Events [Planned]

The in-process event bus only covers events within a single instance. For the central UNS to have full visibility of events across all satellites, events need a cross-instance transport.

### Why Not WebSocket (SubjectUpdate Protocol)

The WebSocket sync is designed for state replication — continuous, last-writer-wins, with full snapshots on reconnect. Events have fundamentally different delivery semantics: discrete, ordered, must not be lost or deduplicated. Mixing both into one protocol would force two conflicting delivery models into one channel.

### Planned Approach: Central Message Broker

A shared message broker (e.g., MQTT, which is already a supported connector) serves as the cross-instance event transport. Each instance publishes events to the broker, and any interested instance subscribes.

```
┌─────────────┐  ┌─────────────┐  ┌─────────────┐
│ Satellite A │  │ Satellite B │  │ Central UNS │
│             │  │             │  │             │
│ IEventBus   │  │ IEventBus   │  │ IEventBus   │
└─────┬───────┘  └──────┬──────┘  └──────┬──────┘
      │ publish         │ publish        │ subscribe
      └─────────────────┼────────────────┘
                   ┌────▼─────┐
                   │  Message │
                   │  Broker  │
                   │  (MQTT)  │
                   └──────────┘
```

- Satellites publish events from their local subjects to the broker
- Central subscribes and feeds incoming events into its local `IEventBus`
- The broker handles fan-out, buffering, and delivery guarantees (QoS)
- Only the original subject (on the satellite) publishes — replicated subjects on central do not re-publish, preventing duplicates

This keeps event transport separate from state sync, with each using the protocol best suited to its semantics.

### Open Questions

- Which message broker to recommend (MQTT is natural since it's already a connector; others possible)
- Event topic structure (per-subject-type? per-instance? hierarchical?)
- Delivery guarantees required (at-least-once? exactly-once?)
- Should event propagation be opt-in per event type, or all events by default?
- Event ordering across instances with clock differences
- Broker as an optional dependency (single-instance deployments don't need it)

## Event Persistence [Planned]

Events need their own persistence layer, separate from the time-series property history. Time-series stores are optimized for continuous numeric values at a path; events are discrete, typed, and carry structured payloads.

### Event Store Interface

An `IEventStore` interface provides write and query capabilities for persisted events:

| Operation | Description |
|-----------|-------------|
| Write | Persist an event (type, timestamp, source subject path, payload) |
| Query | Retrieve events by time range, event type, source subject, or combination |

Like history sinks, event store implementations are subjects themselves — discoverable via the registry. Multiple stores can coexist (e.g., in-memory for recent events, a database for long-term).

### AI Access

Dedicated MCP tools in `HomeBlaze.Mcp`:

| Tool | Parameters | Description |
|------|-----------|-------------|
| `get_event_history` | `from?`, `to?`, `eventType?`, `sourcePath?` | Query persisted events. Queries all `IEventStore` subjects from the registry |
| `get_command_history` | `from?`, `to?`, `commandType?`, `sourcePath?` | Query persisted commands |

### Why Not Reuse Time-Series History

| Concern | Time-Series (property history) | Events |
|---------|-------------------------------|--------|
| Data shape | (path, value, timestamp) — scalar values | (type, timestamp, source, payload) — structured records |
| Semantics | Continuous state — latest value wins, downsampling is natural | Discrete occurrences — every event matters, no downsampling |
| Query patterns | "What was temperature at 3pm?" / "Show trend for last hour" | "What alarms fired today?" / "Show all switch events for floor 2" |
| Storage optimization | Columnar, compression-friendly (numeric time-series) | Row-oriented, indexed by type and source |

### Open Questions

- Concrete `IEventStore` interface design (sync vs async, pagination, streaming)
- Which backing stores to support initially (SQLite? PostgreSQL? Same DB as history sink?)
- Retention policy for events (separate from property history retention)

## Key Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Event model | Immutable records implementing `IEvent` | Timestamped, pattern-matchable, extensible by plugins |
| Subject event declaration | `IObservable<TEvent>` on the subject | Static discovery via registry, no external publishing, standard Rx pattern, composable |
| System-wide subscription | `IEventBus` relaying all subject streams as `SubjectEvent` | Single entry point for cross-cutting concerns (logging, AI, audit, alarms) |
| Bus content | Events only, each with its source subject | Commands have one handler and an answer, which a broadcast stream cannot model |
| Separation from property changes | Events are a distinct mechanism | Property changes are continuous state; events are discrete occurrences |

## Open Questions

- Cross-instance event propagation strategy
