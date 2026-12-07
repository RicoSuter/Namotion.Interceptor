---
title: Security
navTitle: Security
status: In Progress
---

# Security Design

## Overview

Security in HomeBlaze covers graph-level authorization (who can read and write which properties, invoke which methods and read which history), inter-node authentication, and MCP access control. Graph authorization is implemented for the built-in AI agents and the external `/mcp` endpoint; roles for people in the browser, inter-node authentication and per-client MCP identity are planned. The operator guide is [Authorization](../../administration/authorization.md).

## Graph Authorization [In Progress]

Authorization is role-based, with roles as data. The generic engine is the library `Namotion.Interceptor.Authorization`, see its [documentation](../../../../../../../../docs/authorization.md) and [design](../../../../../../../../docs/design/authorization.md): rules select members of the graph by path, type and tag, roles hold allow and deny rules and include other roles, and `AuthorizationDefinition.Create` compiles the rules once and `Compile` turns the roles of one principal into an immutable policy. `HomeBlaze.Authorization` supplies what the library leaves to the application: the roles, the tags, the actions and the system rules.

| Part | Implementation |
|------|----------------|
| Actions | `read`, `write` (built into the library), `execute`, `history` and `edit` (`AuthorizationActions`) |
| Tags | `HomeBlazeMemberTagProvider` tags members from the existing markers: `state`, `configuration`, `secret`, `query`, `operation`, `requires-confirmation`, `requires-user-interface`, `subjects`, `attribute`, `metadata`. No subject type needs an attribute of its own. The tags of a member are cached until an attribute is added to it, and only a property of type `MethodMetadata` is read |
| Built-in roles | `reader` (read and history on every member, execute on queries), `operator` (`reader`, write on every member, execute on operations), `agent` (`operator` and edit on pages) and `everything` in code (`BuiltInRoles`), always present, not editable, names reserved. They are broad: `operator` allows every write and operation the system rules leave, so `AllowedTools` decides what an agent does; restriction is the job of custom roles |
| Custom roles | The `Roles` dictionary of the single `Authorization` subject, a `[Configuration, InlinePaths]` dictionary of `Role` subjects with `Includes`, `Allow` and `Deny`, stored in a JSON file such as `Files/Authorization.json` |
| System rules | `SystemRules`, compiled into every policy as the library's system deny rules |
| Policies | `AuthorizationService.GetPolicy(roleNames)` |
| Enforcement | `AuthorizationMcpAccessPolicy`, the `IMcpAccessPolicy` of the MCP tools, and `PropertyReadAccess` for page expressions |

### System Rules

`SystemRules` holds the deny rules listed in [System Rules](../../administration/authorization.md#system-rules), which apply to every non-human client. The policy decides an operation that requires confirmation or a user interface through its tag and system rule. `McpMethodInvoker` refuses such an operation as well, before it asks the policy, so the client is told the actual reason and a configuration without the policy, such as `AllowAllMcpAccessPolicy`, still fails closed. `[Browsable(false)]` stays separate: it decides what user interfaces list, not who may reach it.

### Policies

`AuthorizationService` finds the `Authorization` subjects in the registry and compiles the built-in roles, the custom roles of the single `Authorization` subject, the system rules, the actions `read`, `write`, `execute`, `history` and `edit`, the tag provider and the path provider `RulePathProvider`. It builds the paths of the MCP tools (`StateAttributePathProvider`), so that a path pattern matches the paths the tools build, and names every other attribute by the name of its property, `@` and its own name, such as `Temperature@Unit` also for an attribute declared in C# as `Temperature_Unit`, and every metadata member, such as `Temperature@HomeBlaze:Metadata`, with or without a value, as the tools list metadata only while it has one and a rule must decide the first write of metadata as it decides a later one.

- **Cache**: one policy per distinct set of role names, ignoring order. Names are lowercase ASCII (`NameRules`) and compare ordinally, so no name can look like another. A change of an `Authorization` or a `Role`, observed through property changes and the lifecycle, builds a new snapshot; a policy once handed out never changes. After a rebuild, `PoliciesChanged` is raised on the thread pool, on which started agents check their roles again. The service is thread-safe.
- **Concurrent edits**: when the graph or a role list changes while a snapshot is built, its enumeration throws; the snapshot is built once more, and when that fails as well, a stale snapshot of the built-in roles makes custom roles unavailable for that call, so the error never reaches an agent turn or `ApplyConfigurationAsync`.
- **Errors**: no name at all, an empty or unknown name, a role that does not compile, a custom role whose name breaks the rule for names, or a custom role while several `Authorization` subjects exist gives `AuthorizationPolicy.DenyAll` with the reason. A policy never partially applies.
- **Statuses**: each `Role` shows why it cannot be used, from compiling it on its own, a `Warning`, for a role that compiles, when a path pattern without a wildcard resolves in the graph to an entry of a folder or collection and so matches no member (the role stays usable, because the result depends on the graph at the time of the check); each `Authorization` shows when it is one of several. Statuses are written in the background after a change. `GetUnavailableRoles` lists the custom roles that exist but cannot be used with the reason, which the role picker shows.
- **Single instance**: `Authorization` is `[SingleInstance]`. A second one (a copied or restored file) disables all custom roles until it is removed, while the built-in roles keep working, so two sets of roles are never merged silently.
- **No creation by clients**: an agent or `/mcp` client cannot create an `Authorization` or a `Role`, which would disable the custom roles or define roles that principals already name. The only files the tools create are Markdown pages, and the [page write rules](ai.md#page-write-rules) refuse every added block that is no layout block (`[PageLayout]`), whatever its type and however deeply it is nested; metadata files are never loaded as subjects and refuse keys that start with `$`; the create dialog of a folder lets a person pick the type; adding a plugin and starting an OPC UA client require confirmation.

### Principals

| Principal | Policy |
|-----------|--------|
| Built-in agent | Its `Roles`, default `["operator"]`, which allows every write and operation the system rules leave but does not edit pages (`agent` adds `edit`), so `AllowedTools` is the gate of an agent with the default. A chat turn and a background run take `AllowedTools` once; each tool call, also one through the agent MCP route of the Claude CLI provider, fetches the policy of the current `Roles` (`AuthorizationMcpAccessPolicy.BeginCall`, cached per compiled snapshot) and decides the whole call with it, so a removed role is refused at the next call while a call stays consistent. Roles that yield `DenyAll`, also an empty or null list, show "Invalid roles: ..." in the agent's status, and the turn runs with tools that deny everything |
| Watch paths of an agent | The agent's `Roles`, read when a background run starts, so the background message holds only what the agent's tools may read, and a watched change starts a run only when the agent's tools read the property, that is `get_property` resolves its path back to it |
| External `/mcp` | `everything` with the system rules, and `McpServer:ReadOnly` |
| People in the browser | No policy yet |

### Enforcement

`HomeBlazeMcpConfigurationFactory.Create` takes the access policy and sets it on the `McpServerConfiguration`, with `McpServer:ReadOnly` wrapped in `ReadOnlyModeAccessPolicy`, which also denies `write`, `edit` and every write of metadata, so every tool provider, including the one of `HomeBlaze.History.Mcp`, decides with `configuration.AccessPolicy.IsAllowed`, `TryGetReadableProperty` and `TryGetReadableSubject`. The agent route of the Claude CLI provider serves the turn's tool set, so it is covered.

The action each tool needs and the text it refuses with are in [Actions](../../administration/authorization.md#actions). The mechanisms:

| Tool | With a policy |
|------|---------------|
| `browse`, `search`, `get_property`, `set_property` | The rules of `Namotion.Interceptor.Mcp`: hidden reads as missing, writable needs `write` |
| `invoke_query`, `invoke_operation`, Markdown tools | `McpMethodInvoker` resolves the subject with `TryGetReadableSubject` and checks the method |
| `get_property_history` | The path is resolved with `TryGetReadableProperty`, and the store is queried with the recorded path of the resolved property (`GetHistoryPath`), whichever spelling the client used |
| `SetMetadata`, `SetOrder` | `IMcpMetadataAccessPolicy` decides about the metadata member of the target or, while there is none, about a description of the one the first write adds (`MetadataAuthorization`), so a refused call adds nothing. An access policy that does not implement it refuses every write of metadata |
| `GetOrder`, `SetOrder`, `SearchMetadata` | A value transformation of the configuration (`IMcpValueTransformation`) reduces the `order` of a folder and its property `ChildOrder` where the built-in tools `get_property`, `browse`, `search` and `set_property` return or compare them, `McpMethodInvoker` hands the same transformations to page expressions of a query through `PropertyReadAccess`, and `SearchMetadata` compares the transformed metadata, so a hidden name cannot be confirmed by searching for it. Other results of `invoke_query`, such as the text of `ReadRawContent`, are method results and are not filtered |

**Page expressions.** `ReadEvaluatedContent` is a query of the shared page subject, called with the MCP arguments, so the caller cannot be passed in, and agents and people read the same page concurrently. `McpMethodInvoker`, which every method and Markdown tool calls through, therefore sets an ambient read check (`PropertyReadAccess`, an `AsyncLocal`) from the configuration's access policy for the duration of each query, and `MarkdownExpressionContext` resolves a property the check refuses as missing, which renders empty like a secret. Agents and `/mcp` clients get the same rule in one place, and a scope is entered for every method, without a check for an operation, so a check of the calling flow never carries over.

- **The check** (`McpPageReadAccess`) builds the property's path from the root and requires `TryGetReadableProperty` to resolve that path back to the same property, so a property below a hidden branch renders empty although the policy allows to read it. The path names every member, the tools' segments and otherwise the member's name, so an expression may read a member the tools do not list, such as a derived title. A property without a path fails closed. The answers are cached per property for one query.
- **Values**: an expression shows the value of a readable property after the value transformations of the configuration (`PropertyReadAccess.GetValue`), as `get_property` returns it, so a folder's `order` and `ChildOrder` name only the children the tools list.
- **Value maps**: the `map` pipe applies a map only when one of its members passes the check, so a map below a hidden branch, or one whose members the policy all hides, reads as a missing one.
- **Queries only**: an operation changes state, and the change handlers, renders and background work it starts would otherwise inherit the caller's check.
- Without a scope, as in the browser, nothing changes. The derived `Value` of a page expression is computed without the check, as it is shared by every caller.

**Known limits.**

- A rule on a derived property applies to that property, even when it is computed from properties the policy does not allow to read.
- The raw source of a page (`ReadRawContent`, and `ReadEvaluatedContent` outside its expressions) includes the non-secret configuration values of its blocks, whatever the roles allow on their subjects.
- The history of a path that does not resolve is not available.
- A subject whose only members other than attributes are secrets is empty for every policy and hidden from every agent and `/mcp` client.
- A started OPC UA server (`HomeBlaze.OpcUa`) is an anonymous read-write gateway over what it exposes and ignores roles. Starting it is an `execute` of **Start**, which requires confirmation, so agents and `/mcp` clients cannot start it.

## Inter-Node Authentication [Planned]

Planned. WebSocket connections between instances (satellite-to-central, primary-to-standby) need authentication to prevent unauthorized nodes from joining the topology.

Likely approach: mutual TLS or token-based authentication on WebSocket connections.

## MCP Access Control [Planned]

Planned. Today every `/mcp` client shares the `everything` policy. With a client identity, the MCP session would carry roles and get its own policy from `AuthorizationService`, as an agent does.

## Key Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Authorization model | Roles as data, rules selecting by path, type, member and tag, compiled per principal | Operators define roles without code; subject types need no attributes, as tags come from existing markers |
| Built-in roles | `reader`, `operator`, `agent`, `everything` in code | Always available, so an installation without `Authorization.json` works, and `operator` leaves the choice of tools to `AllowedTools` |
| System rules | Fixed deny rules for every non-human client | Secrets, configuration, confirmation, agents and the roles themselves must never depend on a role being written correctly |
| Two gates for agents | `AllowedTools` decides the tools, roles what they reach | Tools stay a coarse, visible switch; roles add the fine-grained scope |
| Several `Authorization` subjects | None is used | Merging two role sets silently could grant more than either intends |
| Page expressions | Ambient `AsyncLocal` read check | The shared page subject cannot receive the caller, and a per-caller service does not reach it |
| Inter-node auth | Deferred | Focus on graph authorization first |

## Open Questions

- Roles of people in the browser, the role editor and a "preview as" tester
- Inter-node authentication mechanism (TLS, tokens, certificates)
- MCP session identity model
- Authorization for cross-instance operation proxying
- Audit integration: logging authorization decisions (see [Audit](audit.md))
