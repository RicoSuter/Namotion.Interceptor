# Namotion.Interceptor: from a class to a live system

Status: approved

- Episode: `00-intro`
- Sources: `README.md`, `docs/interceptor.md`, `docs/generator.md`
- Target length: 11 to 12 min
- Viewer: a .NET developer who knows C# and has not used the library before.

## Promise

After watching, the viewer can turn a plain C# class into a tracked subject, react to its changes and derived values, and wire it into a host that shares it over MQTT, a REST API with Swagger UI and a GraphQL subscription. The problem it solves: keeping an in-memory model, its UI and external systems in sync without writing change plumbing by hand.

This is the only episode that says the library's name aloud.

## Chapters

Ranked by importance. Concepts on the running sample; details stay in the docs.

| # | Chapter | Budget | The viewer learns |
|---|---|---|---|
| 1 | Hook | 0:35 | the problem (glue code) and the result: a write in Swagger UI heats a coffee machine over MQTT and streams back through GraphQL |
| 2 | The packages | 1:00 | the packages, how they depend on each other, the main feature of each |
| 3 | A subject | 1:05 | install, `[InterceptorSubject]`, partial properties, derived properties, the machine as a graph |
| 4 | The context | 0:50 | why a context exists, one call per feature, inheritance, attach and detach, the collection rule |
| 5 | Tracking | 1:20 | one stream of changes, derived values recalculate on their own, what that solves for a UI |
| 6 | Under the hood | 1:40 | what the generator writes, the interceptor chain, equality check and validation as interceptors, the read chain, your own interceptor |
| 7 | Sharing over MQTT | 1:30 | two apps, hosting in DI, MQTT server and client source, the same class with a different context, local-first writes |
| 8 | Swagger UI and GraphQL | 2:00 | REST with Swagger UI, a GraphQL subscription, validation in both apps, the live demo |
| 9 | Recap | 0:35 | what they can do now, the next episodes |
| | **Total** | **10:35** | |

Revised after the script review (story, wording and correctness reviews): generator and interceptors merged into "Under the hood" after Tracking, the full stack split into two chapters, detail beats (Dynamic, method interception, ordering attributes, change origin, queue and per-property subscriptions, transactions, retry queue) left to their episodes. The chapter sections below keep the original planning notes; `script.yaml` is the current storyboard.

### 1. Hook (0:35)

- Learns: the end result first. A plain class, a few lines of setup, and the same coffee machine is shared over MQTT, written from Swagger UI and watched live through a GraphQL subscription.
- On screen: the full-stack split recording (Swagger UI left, GraphQL IDE right) plays a short stretch: execute `{"boiler.targetTemperature": 95}`, the subscription stream starts climbing. The camera pulls back into the architecture flow (Machine, MQTT, Dashboard, Swagger UI, GraphQL) that chapter 8 builds up again. Title card names the library.
- Sample code: none
- API: none

### 2. The libraries (1:30)

- Learns: the library is a family of packages around one core. The core and the source generator make classes interceptable; Tracking adds change events, derived properties, lifecycle and transactions; Validation, Registry and Hosting build on Tracking; Connectors (MQTT, OPC UA, WebSocket, Modbus) build on the Registry; integrations (ASP.NET Core, Blazor, GraphQL, MCP) put subjects into familiar frameworks. Each feature is switched on with one `With...()` call on the context, so you take only what you need. Synchronization goes both ways: the model changes and connectors send it out, external data arrives and the model updates.
- On screen: a package dependency FlowDiagram (`'up'` or `'right'`) builds layer by layer, one color per area as in the README feature graphic (Tracking green, Registry purple, Validation yellow, Hosting orange, Connectors red, integrations blue): Core with the Generator beside it (a "compile time" pill), then Tracking, then Validation, Registry, Hosting, Blazor, GraphQL, then Connectors and MCP, then MQTT, OPC UA, WebSocket, Modbus, and ASP.NET Core with its three dependencies. The camera then moves over the layers while each package node grows its key feature pills, taken from the README feature graphic: Tracking `WithFullPropertyTracking()` (observable and queue changes, derived properties, context inheritance, lifecycle, equality check) and `WithTransactions()`; Validation `WithDataAnnotationValidation()`; Registry `WithRegistry()` (subject "reflection", property attributes); Hosting `WithHostedServices()`; Connectors `WithSourceTransactions()`. A bidirectional arrow between a connector and an outside system closes the chapter. The nodes the episode uses (Core, Generator, Tracking, Registry, Validation, MQTT, ASP.NET Core, GraphQL) keep a highlight as the roadmap for the rest of the video.
- Sample code: none (package and method names only, as pills)
- API: project references between `src/Namotion.Interceptor*/*.csproj` (Tracking on Core; Validation, Registry, Hosting, Blazor, GraphQL on Tracking; Connectors and MCP on Registry; MQTT, OPC UA, WebSocket, Modbus on Connectors; OPC UA also on Dynamic; Dynamic on Core; ASP.NET Core on Registry, Connectors and Validation); the `With...()` extensions in each package's `InterceptorSubjectContextExtensions.cs`.

### 3. A subject (1:10)

- Learns: install three packages; mark a class `[InterceptorSubject]`, declare properties `partial`, add a `[Derived]` property; subjects reference subjects, which makes an object graph. Owned state has an `internal set`, configuration is public (one sentence, no rules tour).
- On screen: terminal capture of `dotnet add package` for the three packages. The `Boiler` code card types in; `IsHot` lights up with a `Pill` "derived". The card shrinks into the Boiler node of a `'down'` FlowDiagram that grows the whole machine: Coffee machine, Boiler, Pump, Water tank, Bean hopper, Recipes.
- Sample code: domain `videos/domain/Coffee/Boiler.cs` regions `Boiler`, `IsHot`; `CoffeeMachine.cs` region `CoffeeMachine` (property list only, via a new nested region `Properties` if needed).
- API: `InterceptorSubjectAttribute`, `DerivedAttribute` (src/Namotion.Interceptor/Attributes/).

### 4. The context (0:50)

- Learns: a context holds the services that make subjects behave (tracking, validation, ...). Create it once, pass it to the root; children assigned to properties inherit it. Replacing a child detaches the old one and attaches the new one.
- On screen: `Context` region types in, then morphs to add `new CoffeeMachine(context)`. A soft context halo flows from the machine node down to every child in the diagram. The water tank node swaps out: the old one fades with a pink `Pill` "detached", the new one arrives with a green "attached".
- Sample code: `sample/Basics/Program.cs` regions `Context`, `ReplaceWaterTank`
- API: `InterceptorSubjectContext.Create()` (src/Namotion.Interceptor/InterceptorSubjectContext.cs), `WithFullPropertyTracking()` (src/Namotion.Interceptor.Tracking/InterceptorSubjectContextExtensions.cs)

### 5. What the generator writes (1:05)

- Learns: the source generator expands each partial property into a getter and setter that route through the context, adds a constructor that takes the context, implements `INotifyPropertyChanged`, and emits static property metadata. Everything is generated at compile time: no proxies and no reflection on property access. Optional `OnXxxChanging` and `OnXxxChanged` hooks exist (one line, one pill).
- On screen: the `TargetTemperature` line of the Boiler card splits open into a FlowDiagram of a write: setter, hooks, interceptor chain, field, `PropertyChanged`. Pills for "constructor (context)", "INotifyPropertyChanged", "metadata" arrive around the class. No generated code on screen (it is not region-marked); the diagram carries it.
- Sample code: domain `Boiler.cs` region `Boiler`
- API: `IInterceptorSubject` (src/Namotion.Interceptor/IInterceptorSubject.cs), generator output as documented in docs/generator.md "What Gets Generated" (verified against `src/Namotion.Interceptor.Generator.Tests/Snapshots/`).

### 6. Tracking (1:40)

- Learns: subscribe once to every change in the graph; each change carries the property, old and new value. Derived properties record what they read and recalculate when it changes, across subjects: temperature makes the boiler hot, which makes the machine ready. Raising the target reverses the chain.
- On screen: `ChangeObservable` code card. Terminal capture of the Basics sample streams the change lines as the simulator heats the boiler: `Boiler.Temperature 91.61 -> 92.01`, `Boiler.IsHot False -> True`, `CoffeeMachine.Status Heating 92 °C -> Ready`, `CoffeeMachine.IsReady False -> True`. Next to it a small dependency FlowDiagram (Temperature, IsHot, IsReady, Status) pulses edge by edge in sync. Then `TargetTemperature 93 -> 95` and the pulses run again, turning the machine back to heating.
- Sample code: `sample/Basics/Program.cs` regions `ChangeObservable`, `RaiseTarget`
- API: `GetPropertyChangeObservable()` (src/Namotion.Interceptor.Tracking/InterceptorSubjectContextExtensions.cs), `SubjectPropertyChange.GetOldValue<T>()`, `GetNewValue<T>()` (src/Namotion.Interceptor.Tracking/Change/)

### 7. Interceptors (1:00)

- Learns: every read and write runs through a chain of interceptors; each calls `next` and can act before and after. Tracking, validation and connectors are all interceptors. Writing your own takes a few lines.
- On screen: nested pipeline diagram (equality check, derived properties, change events, your interceptor, field write in the middle), a value rides in and back out. `LoggingInterceptor` code card, then `WithService` registration. Terminal capture shows its log lines, including the recalculated derived values, which pass through the same chain (a `Pill` "derived values too").
- Sample code: `sample/Basics/LoggingInterceptor.cs` region `LoggingInterceptor`; `sample/Basics/Program.cs` region `RegisterInterceptor`
- API: `IWriteInterceptor`, `PropertyWriteContext<T>`, `WriteInterceptionDelegate<T>` (src/Namotion.Interceptor/Interceptors/), `WithService` (src/Namotion.Interceptor/InterceptorSubjectContextExtensions.cs)

### 8. The full stack (3:05)

- Learns: register the context and the subject in the host's DI container. The machine app runs the simulator and shares the machine through an MQTT server. The dashboard app mirrors its own machine through an MQTT client source, so both models stay in sync both ways. One line maps REST endpoints (with Swagger UI), three lines add a GraphQL query and subscription. Data annotations validate writes; an out-of-range target is rejected with a 400. Connector code is the same shape for OPC UA, WebSocket and Modbus (one sentence).
- On screen:
  - Architecture FlowDiagram builds step by step: Simulator, Machine app, MQTT broker (port pill `5302`), Dashboard app, Swagger UI, GraphQL.
  - Code cards: `MachineHost` (context with registry and validation, singleton, simulator, MQTT server), then morph to `DashboardHost` (MQTT client source), then `WebApis` (MapSubjectWebApis, GraphQL, Swagger).
  - Live split recording: Swagger UI executes target 95 (response 200); a `95` pill rides from Dashboard over MQTT to the Machine node; the GraphQL subscription in the right window streams the temperature climbing until the status reads Ready. Then target 120: 400 with "must be between 85 and 96", a pink pill stops at the Dashboard node.
- Sample code: `sample/Machine/Program.cs` region `MachineHost`; `sample/Dashboard/Program.cs` regions `DashboardHost`, `WebApis`
- API: `AddMqttSubjectServer`, `AddMqttSubjectClientSource`, `MqttServerConfiguration`, `MqttClientConfiguration`, `MqttPathProviderMapper` (src/Namotion.Interceptor.Mqtt/), `DefaultPathProvider` (src/Namotion.Interceptor.Registry/Paths/), `WithRegistry()` (src/Namotion.Interceptor.Registry/), `WithDataAnnotationValidation()` (src/Namotion.Interceptor.Validation/), `MapSubjectWebApis<T>` (src/Namotion.Interceptor.AspNetCore/), `AddSubjectGraphQL<T>` (src/Namotion.Interceptor.GraphQL/)

### 9. Recap (0:30)

- Learns: a subject, a context, tracking and derived values, interceptors, the full stack in a host. Each building block has its own episode.
- On screen: the package diagram from chapter 2 returns; the nodes the episode covered pulse as the recap names them, the others point to their episodes; closing card.
- Sample code: none
- API: none

## Companion sample

- Projects:
  - `sample/Basics/Basics.Sample.csproj` (console): creates the machine, subscribes, registers the logging interceptor, runs the simulator deterministically in steps (no clock) and prints the interesting changes. Arguments select the capture: `tracking`, `interceptor`.
  - `sample/Machine/Machine.Sample.csproj` (ASP.NET Core): machine, simulator, MQTT server, `/status`.
  - `sample/Dashboard/Dashboard.Sample.csproj` (ASP.NET Core): mirrored machine via MQTT client source, context with registry and data annotation validation (so the API rejects 120 with a 400), `MapSubjectWebApis` at `api/machine`, NSwag Swagger UI, HotChocolate GraphQL with in-memory subscriptions.
- Topics: `MqttPathProviderMapper(new DefaultPathProvider('/'))` on both sides, so the shared domain needs no `[Path]` attributes (topics like `Boiler/TargetTemperature`).
- Ports: machine 5300, dashboard 5301, MQTT broker 5302.
- Pages: Swagger UI `/swagger` and the GraphQL IDE (Nitro) `/graphql/` of the dashboard, both served locally. No custom page needed.
- Simulator: default (heats from 20 °C to 93 °C at 2 °C/s); the demo raises the target to 95.
- Demos: `full-stack` is one split recording of the dashboard's two pages: Swagger UI left, the GraphQL IDE right with `subscription { root { status boiler { temperature targetTemperature } } }` running. `prepare` starts recording right after the apps start, so the machine is still cold; the target is raised to 95 mid-climb (around 50 to 60 °C) so the subscription visibly climbs to Ready. Marks: `subscribed`, `execute-95`, `ready-95`, `execute-120`, `rejected`.
- Terminal captures: `install` (`dotnet add package` of the three packages in a scratch project), `tracking`, `interceptor` (the Basics sample with an argument).

## Coffee machine recap

Not a recap: this episode introduces the domain in chapter 3 (the machine as an object graph) and the simulator in chapter 6.

## Left out

| Doc section | Reason |
|---|---|
| README Validation, Registry, Transactions, Integrations list (Blazor, MCP, Hosting) | documented; each has its own episode. Validation and the registry appear only as the one call the full stack needs |
| README Lifecycle details, queue and per-property subscriptions | documented; the tracking episode covers them |
| interceptor.md service resolution, fallback contexts, service ordering attributes | documented: detail beyond the concept |
| interceptor.md read pipeline, method interception (`WithoutInterceptor`) | documented; one sentence says reads and methods can be intercepted too |
| generator.md supported features (interface defaults, precedence, virtual/override, new/sealed, access modifiers, init/required, nested, inheritance, partial spanning, namespaces) | documented: edge cases beyond the concept |
| generator.md limitations, diagnostics, hierarchy hazards, hand-written base classes and subclasses | documented: troubleshooting and advanced scenarios |
| generator.md performance list, troubleshooting | documented; "no reflection on property access" is the one point the video makes |
| README Dynamic (`Namotion.Interceptor.Dynamic`) | documented; registry episode |
| README Package Reference tables | replaced by the libraries chapter |
| README extension points table | documented; interceptors are shown, lifecycle handlers, custom validators and custom connectors get their episodes |

## Doc mismatches

Two research passes checked the docs against the code. A separate docs pull request is fixing the confirmed ones (except transactions, which #661 fixes); the video follows the code.

- README Lifecycle: detach order is reversed (Bob detaches first), and the snippet has no code that prints anything.
- README Change Tracking: output is shown as synchronous, but the observable delivers on the thread pool by default (order preserved). The Basics sample uses `ImmediateScheduler.Instance` so the terminal capture is deterministic.
- README Generator: the field write is the innermost step of the chain; `OnXxxChanged` and `PropertyChanged` run after the chain and only when the value was written.
- Generator constructors: the context constructor is decided from the first declared constructor only; a parameterless constructor declared after another was not detected (generator fixed on this branch; #680 documents the old rule).
- "Zero runtime reflection": metadata uses reflection once per type; property access uses none. The video says "no reflection on property access".
- generator.md package reference uses `OutputItemType="Analyzer"` metadata that a plain `PackageReference` does not need.
- `WithFullPropertyTracking()` also registers the lifecycle interceptor; `ILifecycleHandler` is a Tracking interface, not core; `WithService` adds only if no service of that type exists; the interceptor chain is cached per context and rebuilt when services change; the write pipeline diagram puts validation before the equality check; reads do not receive a value; `ILifecycleHandler` XML doc names flags that do not exist (`IsAttached`, `IsDetached`).
- README Transactions overpromises "applied together" and "notifications only after commit" (fixed in #661).

Found by the full-stack spike; items 1 to 5 are fixed on this branch in separate `fix:` and `docs:` commits (decide at the end: keep or split into their own pull requests):

1. **Library defect: `MapSubjectWebApis` POST returns 500 instead of 400 for invalid values** with the documented "recommended approach" (`WithDataAnnotationValidation()` on the context). The endpoint takes validators from ASP.NET DI only (`SubjectAspNetCoreServiceCollection.cs:51`), so pre-validation is skipped and the setter throws `ValidationException`. Fixed: the endpoint also runs the subject context's validators, and a `ValidationException` maps to 400. The sample uses only the documented context setup.
2. `docs/aspnetcore.md` says updates apply "atomically"; they are sequential setter calls.
3. A dictionary key in a POST path (`recipes[Espresso].waterAmount`) gives 500 (`int.Parse` in `SubjectRegistryJsonExtensions.cs:195`) instead of 400.
4. The MQTT server and client do nothing, without a warning, when the context has no registry.
5. `MqttServerConfiguration.BrokerHost` doc says "localhost" binds to loopback, but the code calls `IPAddress.Parse` (code reading, not run).
6. `CamelCasePathProvider` cannot be used with `MqttPathProviderMapper` (needs a `PathProviderBase`), so topics stay PascalCase without attributes.
7. Cosmetic: the GraphQL subscription sends the whole root on every property change (12 to 14 messages a second while heating); the NSwag 200 response is documented as octet-stream; the machine logs a validation rejection as "Failed to deserialize MQTT payload".
