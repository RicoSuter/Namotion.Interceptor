---
title: Versioning and Compatibility
navTitle: Versioning
status: Implemented
---

# Versioning and Compatibility Design

## Overview

Plugins and the host must be independently upgradeable. This is achieved through focused packages that are made for plugins, snapshots of their public API and a check of the references of each plugin when it is loaded.

## Abstractions Layering [Implemented]

Plugins depend on abstractions packages (`*.Abstractions`) and, for UI, on shared component libraries (`*.Components.Shared`), never on other packages of HomeBlaze. The host provides implementations at runtime. How the projects are named is described in [Project Structure](../project-structure.md#naming).

```
Namotion.Interceptor                    <- stable core (interception, attributes,
                                           registry, change tracking)

HomeBlaze.Abstractions                  <- minimal shared platform interfaces
                                           (ITitleProvider, IIconProvider, etc.),
                                           property metadata and paths

HomeBlaze.Components.Abstractions       <- UI component contracts

HomeBlaze.Storage.Abstractions          <- document/storage contracts

HomeBlaze.History.Abstractions          <- IHistoryStore, history queries across stores

HomeBlaze.Cameras.Abstractions          <- camera contracts

HomeBlaze.Authorization.Abstractions    <- what the viewer may see and do

Planned:
  HomeBlaze.Devices.Abstractions        <- all plain device interfaces

Third parties add their own:
  MyCompany.Industrial.Abstractions     <- third-party domain abstractions
```

Which area gets its own abstractions package is described in [Project Structure](../project-structure.md#naming).

`HomeBlaze.Devices.Abstractions` is planned. It takes the plain device interfaces, which are today in the folders `Devices` (covers, energy, lights, locks and vehicles), `Sensors`, `Inputs`, `Media` and `Networking` of `HomeBlaze.Abstractions`. Sensors and devices go into one package because most device libraries use both. `HomeBlaze.Abstractions` keeps its root types and the folders `Attributes`, `Common`, `Metadata`, `Messaging`, `Discovery` and `Security`. The move is a breaking change for every device library and plugin, although only their references and usings change. It is therefore done in one step, and before many plugins exist outside of this repository.

New capabilities are added as new interfaces, not changes to existing ones. A plugin that does not implement a new interface simply does not provide that capability. Only an interface that the host alone implements, such as `ISubjectEditService`, can get a new member.

An abstractions package holds contracts, the helpers that read them (the metadata, paths and history of properties, also paths relative to a page) and small helpers that device libraries share, such as `AtomicFile`. Formatting for display and editing belong to the host.

A shared component library holds UI of one area that plugins reuse, such as the history chart in `HomeBlaze.History.Components.Shared`. It may use internal packages, but does not expose them:

- No type of an internal package appears in its public API, which the snapshot shows.
- Its reference to an internal project has `PrivateAssets="compile"`, so the internal types are not visible to a plugin that references the library.

When a plugin needs something that is internal, it moves into an abstractions or shared package, or the API there is improved. A plugin does not copy it and does not reference the internal package. `ProjectReferenceTests` checks the references of the libraries in this repository.

A new option of an existing record or class is an init property, and a new variant of a method is an overload. A further parameter of a constructor or method, also an optional one, breaks every compiled plugin that calls it.

A new value of an enum is added at the end, and the number of an existing value never changes. A compiled plugin holds the numbers, so a value that is inserted in the middle silently gives an old plugin another meaning, which the check at load does not find.

## Plugin Compatibility [Implemented]

The host provides its own version of every abstractions package, whatever version a plugin was built against. A plugin therefore gets the fixes of the host, and its changes of behavior too. The loader refuses a plugin that requires a newer major or minor version of a package than the host has. All packages of HomeBlaze have the version 1.0.0 for now, so the version does not yet say whether a plugin fits. The loader therefore also checks when it loads a plugin that every type and member it references exists, and refuses the plugin with the names of the missing ones. A plugin that is refused is rebuilt against the packages of the host.

## Breaking Change Detection [Implemented]

Tests compare the public API of `HomeBlaze.Abstractions`, `HomeBlaze.Components.Abstractions`, `HomeBlaze.Storage.Abstractions`, `HomeBlaze.History.Abstractions`, `HomeBlaze.Cameras.Abstractions`, `HomeBlaze.Authorization.Abstractions` and `HomeBlaze.History.Components.Shared` with a snapshot (`VerifyChecksTests.PublicApi.verified.txt`), so every removal and signature change shows in the diff of a pull request, which lists it with its migration step.

## Versioning Rules [Planned]

The rules once HomeBlaze packages are published with their own versions. Until then breaking changes are allowed.

| Package | Policy |
|---------|--------|
| `Namotion.Interceptor` | Strict semver. Breaking changes extremely rare |
| `HomeBlaze.*.Abstractions` | Strict semver. New interfaces in minor versions, existing stable within major |
| `HomeBlaze.*.Components.Shared` | Strict semver. New components and parameters in minor versions |
| `HomeBlaze` host | Can evolve faster. Internal changes do not affect plugins |
| Wire protocol | Deferred. Version field in Hello/Welcome for future negotiation |

## Wire Protocol Versioning [Planned]

Planned but not yet implemented. The WebSocket protocol (see [WebSocket connector](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/connectors-websocket.md) and [SubjectUpdate format](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/connectors-subject-updates.md)) is actively evolving (Commands/RPC, subscriptions, MessagePack). The Hello/Welcome handshake is prepared for version negotiation (version field), but no version checking or format negotiation is implemented yet. The versioning strategy will be designed once the surface stabilizes.

Requirements for the future design: rolling upgrades must be possible, `SubjectUpdate` format changes must be backward compatible or versioned, approach should support additive changes without breaking existing clients.

## Key Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Plugin compatibility target | Abstraction packages and shared component libraries, not implementation packages | Decouples plugin and host release cycles |
| Abstractions packaging | Start focused, split by domain as boundaries stabilize | Five packages already exist; add more when domain contracts are clear |
| Reusable UI | One shared library per area, extracted when a plugin needs it | A plugin references only the area it uses, and the rest of the UI can change freely |
| Breaking change detection | Public API snapshots and a reference check at load | Shows breaks in review, and refuses a plugin that does not fit instead of failing later |
| Interface evolution | New interfaces for new capabilities | Existing interfaces remain stable within a major version |

## Open Questions

- Wire protocol versioning strategy (deferred until surface stabilizes)
- Plugin minimum abstraction version declaration mechanism
- Cross-major-version migration tooling
