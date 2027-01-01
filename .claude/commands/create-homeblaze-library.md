---
description: Create a new HomeBlaze subject library using the Namotion.Interceptor system
---

# Create HomeBlaze Library

Create a new subject library for HomeBlaze. The subject can be a device, automation, trigger, agent, or any entity that lives in the object graph. The argument is a descriptive term (e.g., `shelly`, `wallbox`, `weather-automation`).

## Usage

`/create-homeblaze-library <subject-term>`

## Prerequisites

First, load and follow the **brainstorming skill** (`superpowers:brainstorming`). This command layers subject-specific context on top of the brainstorming flow. The brainstorming skill drives the conversation structure: understand context, explore approaches, present design incrementally, then implement.

## Phase 1: Research

### Step 1: Understand the subject

Ask the user what they want to build. The argument is a starting point, but clarify:
- What is the subject? (device, automation, trigger, agent, other)
- What does it integrate with? (local API, cloud API, NuGet SDK, MQTT, protocol, nothing external)
- What are the key capabilities? (sensing, control, scheduling, etc.)

If the user provides URLs to API documentation or SDK references, fetch and read them.

### Step 2: Read documentation

Read these directories thoroughly — they define how subjects must be built:

- `docs/*.md` — all interceptor system docs (subject guidelines, registry, lifecycle, tracking, derived properties, etc.)
- `src/HomeBlaze/HomeBlaze/Data/Files/Docs/*.md` — HomeBlaze architecture and general docs
- `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/*.md` — building subjects guide, conventions
- `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/*.md`: the topic pages of the building subjects guide
- `src/HomeBlaze/HomeBlaze/Data/Files/Docs/devices/*.md` — existing device documentation as examples

### Step 3: Read reference implementations

Scan `src/HomeBlaze/Namotion.Devices.*` for existing subject libraries. Read their source to understand the patterns in practice. Compare complexity: hub devices with children (like Philips Hue) vs simpler standalone devices (like GPIO). Pick the closest match to the subject being built as the primary reference.

Also read the corresponding `src/HomeBlaze/Namotion.Devices.*.HomeBlaze/` UI projects to understand the Blazor component patterns:
- `.csproj` structure (Razor SDK, references to subject project + `HomeBlaze.Components.Abstractions`)
- `_Imports.razor` (standard usings for MudBlazor, subject namespace, component abstractions)
- Widget components (`*Widget.razor`) — compact display with `ISubjectComponent`
- Edit components (`*EditComponent.razor`) — configuration forms with `ISubjectEditComponent`
- Setup components (`*SetupComponent.razor`) — initial subject registration (if applicable)

### Step 4: Read interfaces

Read `src/HomeBlaze/HomeBlaze*.Abstractions*/` to understand all available interfaces. Identify:
- Existing interfaces that fit the subject's capabilities
- Missing interfaces that need to be created
- Interfaces that could be generic (shared across multiple subject types)

### Step 5: Discover external API capabilities

If the subject integrates with an external system:
- Fetch and read API documentation from URLs the user provides
- Query live endpoints if the user provides connection details (read-only/GET endpoints only — never execute write operations)
- Check for NuGet SDKs or third-party libraries and their latest versions
- Compare what the API offers against the user's initial feature list — propose additions for user approval

**Rules:**
- Only read-only/GET endpoints — never execute write operations on live endpoints
- Only query live endpoints when the user explicitly provides connection details

### Step 6: Check for generic interface opportunities

Before creating subject-specific state properties, check whether a measurement or capability could apply to other subjects too. Look at what existing subject libraries expose — if 2+ subjects share a measurement, it likely deserves a generic interface in `HomeBlaze.Abstractions`.

**Naming conventions:**
- Follow existing pattern: `I{Concept}Sensor` for sensors, `I{Concept}Controller` for controllable capabilities, `I{Concept}State` for status interfaces
- Use `Electrical` prefix for electrical measurements to avoid ambiguity (e.g., `ElectricalCurrent` not `Current`)
- Keep property names consistent with the interface name
- Name cumulative properties `Total<Modifier><Quantity>` (for example `TotalImportedEnergy`), see [Naming Cumulative Properties](../../src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/properties.md#naming-cumulative-properties)

### Step 7: Present plan

Following the brainstorming pattern, present the plan in incremental sections (200-300 words each), validating each with the user:

1. **Project name** — propose `Namotion.Devices.{Name}` for devices, or `Namotion.{Name}` for non-device subjects (automations, agents, etc.). User confirms.
2. **Purpose & scope** — what this subject does, what it integrates with
3. **Interface mapping** — which existing interfaces to implement, proposed new ones
4. **Subject hierarchy** — which classes, inheritance, child collections (arrays for index-based identity, dictionaries for external IDs)
5. **Property design** — configuration vs state vs derived, internal setters
6. **Background work** — polling, event listening, connectivity patterns
7. **External integration** — API client design, DTOs, authentication
8. **UI components** — which Blazor components to create (Widget, Edit, Setup), what fields/displays each contains, referencing existing `.HomeBlaze` projects as patterns
9. **Feature checklist**: go through every line of the [Feature Checklist](../../src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects.md#feature-checklist) of the guide and answer it with yes, no or later, with the reason. Then add what the library supports beyond those lines

## Phase 2: Implementation

### Design rules

These are critical conventions the implementation MUST follow:

- **Don't recreate subjects in polling loops** — update existing instances. Subjects are stateful and expensive to recreate.
- **Internal setters** — if properties are only set by subject logic (polling, events), use `internal set`. Public setters only for properties that external code should write to.
- **All `[InterceptorSubject]` properties must be `partial`** — initialized in constructors, NOT field initializers.
- **Collections replaced entirely, never mutated** — `Items = newArray`, not `Items[0] = x`.
- **Clean up and simplify** — favor clarity over cleverness.
- **Fix memory leaks** — dispose resources properly, cache HTTP clients, dispose children on replacement.
- **Performance** — avoid allocations in hot paths, parallelize independent API calls.
- **No UI code in the subject project** — subject libraries must be headless-capable.
- **Use System.Text.Json** — use `[JsonPropertyName]` attributes on DTOs only (not on subject properties).
- **Consider separate DTOs from subjects** — deserialize into internal DTOs, then map to subject properties explicitly. This keeps subjects clean and avoids mixing serialization concerns into the domain model.
- **Consider hybrid JSON parsing** — for APIs with dynamic keys (e.g., `"switch:0"`, `"cover:1"`), parse the top level with `JsonElement.EnumerateObject()` and deserialize per-component into typed DTOs.
- **Child collections: arrays vs dictionaries** — use arrays when index is the identity (relay 0, pin 3, phase A). Use `Dictionary<string, T>` when identity comes from external system (API IDs, serial numbers). See docs for details.
- **Inject and use `ILogger<T>`** — constructor-inject `ILogger<T>` for logging errors, warnings, and key lifecycle events. Don't silently swallow exceptions.

### Deliverables

1. **Subject project** — `src/HomeBlaze/Namotion.Devices.{Name}/` (or `src/HomeBlaze/Namotion.{Name}/` for non-device subjects) with all subject classes and `.csproj`
2. **Service extension** — `{Name}ServiceCollectionExtensions.cs` using `AddHostedSubject` pattern
3. **UI project** — `src/HomeBlaze/Namotion.Devices.{Name}.HomeBlaze/` with Blazor components:
   - `.csproj` (Razor SDK, references subject project + `HomeBlaze.Components.Abstractions`, MudBlazor)
   - `_Imports.razor` (standard usings: `Microsoft.AspNetCore.Components`, `MudBlazor`, subject namespace, `HomeBlaze.Authorization.Abstractions`, `HomeBlaze.Components.Abstractions`, `HomeBlaze.Components.Abstractions.Access`, `HomeBlaze.Components.Abstractions.Attributes`)
   - Widget component (`{SubjectName}Widget.razor`): implements `ISubjectComponent` with a compact display. It needs no base class and follows the access rules of building-subjects.md, each explained there:
     - Operations: `RequiresConfirmation` and `RequiresAdministration`, and no confirmation for a safety action, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/operations-and-events.md#operations`
     - Widgets run operations by name through `ISubjectOperationService` and disable the control with `CanInvoke` and `AccessDeniedTexts.Tooltip`, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/widgets.md#permissions`
     - Property writes check `CanWrite`, and a changed configuration goes through an operation of the subject, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/widgets.md#permissions`
     - Widgets check every value they show with `CanRead`, `Read`, `TryRead`, `ReadSubjects` or `TryReadSubjects`, and a hidden value never looks like another value, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/widgets.md#permissions`
     - Queries that show other members take `[FromServices] IUserPermissions`, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/widgets.md#permissions`
     - `[Browsable(false)]` is no access control, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/operations-and-events.md#operations`
     - The Edit operation and edit components: save only through the operation and never load a stored secret, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/creating-and-editing.md#edit-components` and `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/properties.md#secret-configuration`
     - Widget access tests use `WidgetAccessTestBase` and `WidgetReadGuardTests`, see `src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/widgets.md#permissions`
   - Edit component (`{SubjectName}EditComponent.razor`) — implements `ISubjectEditComponent`, configuration form with local state, dirty tracking, `OnInitialized` (NOT `OnParametersSet`)
   - Setup component (`{SubjectName}SetupComponent.razor`) — only if initial discovery/registration is needed (e.g., API key pairing). Not needed for simple IP-based subjects.
   - Subject discovery (`{SubjectName}Discovery.cs` in the device library): only if the device announces itself (mDNS, SSDP, UDP) or a vendor service lists it. Follow `development/subject-discovery.md` in the HomeBlaze docs: a `SubjectDiscovery<TSubject, TResult>` that takes the services it uses, such as `IMulticastDnsBrowser`, `ISsdpSearch` or `IUdpDiscovery`, through its constructor, a result record implementing `IDiscoveryResult<TSubject>` with the type's own `Matches` rule, and `ISubjectDiscoveryComponent` on the Setup component (or the Edit component when there is none).
4. **Documentation** — `src/HomeBlaze/HomeBlaze/Data/Files/Docs/devices/{Name}.md` for devices, or the appropriate `Docs/` subfolder for other subject types
5. **JSON config** — `src/HomeBlaze/HomeBlaze/Data/Files/Devices/{Name}.json` for devices, or the appropriate `Data/Files/` subfolder for other subject types
6. **Solution integration** — add all projects to `src/Namotion.Interceptor.slnx`
7. **HomeBlaze registration** (in a fork it serves to run and debug from source, while the installation loads the library as a plugin, see `development/contributing.md` of the HomeBlaze docs) — add project references to `src/HomeBlaze/HomeBlaze/HomeBlaze.csproj` and register assemblies in `src/HomeBlaze/HomeBlaze/Program.cs` (both the subject assembly and the `.HomeBlaze` UI assembly in the list passed to `TypeProvider.AddAssemblies`)
8. **Tests**: `src/HomeBlaze/Namotion.Devices.{Name}.Tests/`. Every device library needs them, see [Test Project](../../src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects/example.md#test-project) in the guide
9. **New interfaces** (if needed): see "Where code goes" under [Naming](../../src/HomeBlaze/HomeBlaze/Data/Files/Docs/architecture/project-structure.md#naming) in the project structure for the library that takes them

### Verification

- `dotnet build src/Namotion.Interceptor.slnx` — must succeed with 0 errors, 0 warnings
- `dotnet test src/Namotion.Interceptor.slnx --filter "Category!=Integration"` — must pass
- Review feature checklist: go through the [Feature Checklist](../../src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/building-subjects.md#feature-checklist) of the guide again, confirm that every yes is implemented, and report every no and later with its reason
