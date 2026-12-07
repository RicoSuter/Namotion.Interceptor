---
title: Authorization
navTitle: Authorization
---

# Authorization

Roles decide what the built-in [AI agents](ai-agents.md) and the clients of the external `/mcp` endpoint may read, change, run and read the history of. Each agent names its roles, and `/mcp` uses the built-in role `everything`. Fixed system rules apply on top of every role. People in the browser have no roles yet and are not affected. The design is in [Security Design](../architecture/design/security.md#graph-authorization-in-progress).

On this page:

- [Roles and Allowed Tools](#roles-and-allowed-tools): the two gates of an agent
- [Built-in Roles](#built-in-roles): `reader`, `operator`, `agent` and `everything`
- [Custom Roles](#custom-roles): creating `Authorization.json`
- [Rules and Selectors](#rules-and-selectors): what a rule matches and how rules combine
- [Actions](#actions): `read`, `write`, `execute`, `history` and `edit` in the tools
- [System Rules](#system-rules): the deny rules no role can lift
- [One Authorization Subject](#one-authorization-subject): what happens with two
- [Agents](#agents): the `Roles` setting and the "Invalid roles" status
- [External MCP Clients](#external-mcp-clients), [Watch Paths](#watch-paths) and [Page Expressions](#page-expressions)
- [Known Limits](#known-limits)

---

## Roles and Allowed Tools

An agent passes two gates, and a call needs both:

| Gate | Decides | Set with |
|------|---------|----------|
| `AllowedTools` | Which tools a turn has, such as `invoke_operation` or `set_property` | The agent's `AllowedTools`, see [Tools and permissions](ai-agents.md#tools-and-permissions) |
| Roles | What those tools may reach: which subjects and properties are readable for them, which properties they write, which methods they run and which history they read | The agent's `Roles` |

An agent with `invoke_operation` and only the role `reader` cannot run an operation, and an agent with the role `operator` but without `invoke_operation` cannot either. Roles also hide: a subject or property the roles do not allow to read is treated as if it did not exist.

---

## Built-in Roles

The built-in roles are defined in code, always available and cannot be changed. Their names are reserved.

| Role | Allows |
|------|--------|
| `reader` | `read` and `history` on every member; `execute` on `query` |
| `operator` | Everything `reader` allows, and `write` on every member and `execute` on `operation` |
| `agent` | Everything `operator` allows, and `edit` on every page |
| `everything` | Every action on every member |

The [system rules](#system-rules) apply to all four, so even `everything` never reads a secret, writes configuration, runs an operation that requires confirmation or reaches an agent.

- **`reader`** reads every member, also one without a marker, such as a derived title, a property without `[State]` or `[Configuration]` and non-secret configuration. The tools list only state, but such a value reaches a client through page expressions. Read on operations lets `list_methods` list them without allowing them to run.
- **`operator`** allows every write and every operation that the system rules leave. **Replace Content** and **Replace Text** of a Markdown page are operations as well, but they also need `edit` on the page, which `operator` does not allow. This makes it the default of an agent: `AllowedTools` decides which tools the agent has, and the system rules keep secrets, configuration writes, operations that require confirmation and agents out of reach.
- **`agent`** adds `edit` to `operator`: the agent may change the text of pages and their layout blocks. Give it to an agent whose page tools you enable, see [Changing pages](ai-agents.md#changing-pages). A custom role can give it to people or agents for some pages only, such as `operator` plus `edit` on `Docs/**`.
- The built-in roles are broad on purpose; restrict an agent with a custom role.
- **`everything`** is the role of `/mcp`.

### Tags

Rules select members by tag. HomeBlaze tags each member from its markers:

| Tag | Member |
|-----|--------|
| `state` | A property marked `[State]` |
| `configuration` | A property marked `[Configuration]` |
| `secret` | A configuration property marked as secret, which also has `configuration` |
| `query` | A method marked `[Query]` |
| `operation` | A method marked `[Operation]` |
| `requires-confirmation` | An operation that requires confirmation, which also has `operation` |
| `requires-user-interface` | An operation that requires a user interface, such as a dialog, which also has `operation` |
| `subjects` | A property that can hold subjects, such as the children of a folder |
| `attribute` | An attribute of a property, such as its metadata |
| `metadata` | The metadata of a subject, `HomeBlaze:Metadata`, or of a property, `Temperature@HomeBlaze:Metadata`, which is also an `attribute` |

A member can have several tags, such as a property that is both `[State]` and `[Configuration]`. A tag that is not in this table makes the role fail to compile, so a misspelled tag in a `deny` cannot silently match nothing.

---

## Custom Roles

Custom roles live in one `Authorization` subject. Create it in the subject browser (type `Authorization`, category System) or as the file `Files/Authorization.json` with any editor, then write the roles in the file. Its roles are then reachable at the path of the subject followed by the role name, such as `/Authorization/light-operator`.

This file defines a role for an agent that switches and dims the lights, except in the bedroom, and otherwise only reads:

```json
{
  "$type": "HomeBlaze.Authorization.Authorization",
  "roles": {
    "light-operator": {
      "includes": [ "reader" ],
      "allow": [ { "types": [ "HomeBlaze.Abstractions.Devices.Light.ILightbulb" ], "paths": [ "**/TurnOn", "**/TurnOff", "**/Toggle", "**/SetBrightness" ], "actions": [ "execute" ] } ],
      "deny": [ { "paths": [ "Devices/Bedroom/**" ], "types": [ "HomeBlaze.Abstractions.Devices.Light.ILightbulb" ], "actions": [ "execute" ] } ]
    }
  }
}
```

- **`includes`** takes over the rules of `reader`, so the agent still sees and reads everything else.
- **`allow`** runs the four operations on every subject that is an `ILightbulb`, such as a Philips Hue light, wherever it is: a pattern `**/Name` selects the member of that name anywhere. A light that does not implement `IBrightnessController` has no `SetBrightness`, so that pattern matches nothing there.
- **`deny`** removes them again for the lights at and below `/Devices/Bedroom`; `/**` makes the pattern cover the whole branch. A pattern starts at the root and has no leading `/`, so it is `Devices/Bedroom/**`.

Give an agent this role with `"roles": ["light-operator"]` and allow `invoke_operation`, see [Agents](#agents). The role allows no `write`, so the agent cannot write a property even with `set_property` allowed.

A role has these settings, each optional:

| Setting | Meaning |
|---------|---------|
| `includes` | The names of built-in or custom roles whose rules this role takes over, transitively |
| `allow` | Rules whose matches are allowed |
| `deny` | Rules whose matches are denied, whichever role allowed them |

The property panel of a role shows two values:

- **`Status`**: why the role cannot be used, or empty. "The name 'reader' is reserved for a built-in role." for the name of a built-in role, where agents naming `reader` keep the built-in role; "The role name is not valid." with the rule for a name that breaks it; or why the rules do not compile, such as "Role 'light-operator' includes 'readers', which is not defined.", "Action 'run' of role 'light-operator' is not a known action." or "Path pattern '/Devices/**' of role 'light-operator' starts with the path separator '/'; patterns start at the root, so remove the leading separator.".
- **`Warning`**: hints about rules that likely do not do what they say, or empty; the role stays usable. "Path pattern 'Devices/Kitchen' names a subject, not a member, and matches nothing; use 'Devices/Kitchen/**' for the subject and everything below it, or 'Devices/Kitchen/*' for its members." for a pattern without a wildcard that names an entry of a folder. The patterns are checked against the graph when the roles change, so a subject that appears later is found at the next change of a role.

Role names, of the built-in and of custom roles, use lowercase letters `a-z`, digits `0-9`, `.`, `-` and `_`, start with a letter or a digit and have 1 to 64 characters, such as `light-operator`. They compare exactly, so `Reader` is not the role `reader`. A change of the file applies to the next tool call of each agent, also within a running turn.

---

## Rules and Selectors

A rule has three selectors and a list of actions. It applies to an action on a member when the action is listed and every selector that is not empty matches. Within one selector, any value may match.

| Selector | Matches when |
|----------|--------------|
| `paths` | A pattern matches the path of the member, or, for a pattern `**/Name`, the member's name wherever it is, see [Path Patterns](#path-patterns) |
| `types` | The subject is of a type or implements an interface with that full name, such as `HomeBlaze.Abstractions.Devices.Light.ILightbulb`. A name without its namespace, such as `ILightbulb`, makes the role fail to compile, so it never silently matches nothing. |
| `tags` | The member has every listed [tag](#tags). For "any of these tags", write one rule per tag |

Rules combine like this:

1. Nothing is allowed to begin with.
2. Everything any allow rule of the roles matches is added. Naming several roles is the same as one role that includes them all.
3. Everything any deny rule of the roles, or any [system rule](#system-rules), matches is removed. A role cannot undo a deny of a role it includes, so reusable roles should mostly allow.

A subject is readable for the tools when at least one of its members is readable and, on at least one way from the root, the properties that hold it are readable. A `deny` of `read` on a branch therefore hides its subjects, unless they are also held outside it, for example for an agent that may operate everything but the cameras:

```json
"household": {
  "includes": [ "operator" ],
  "deny": [ { "paths": [ "Devices/Cameras/**" ], "actions": [ "read", "write", "execute", "history" ] } ]
}
```

A role that does not include `reader` must also allow `read` on the properties that hold subjects along the way, for example with a rule on the tag `subjects`, or everything below the root is hidden.

### Path Patterns

A path pattern is written as the tools build paths, with `/` and `[InlinePaths]` flattened, and matches the paths of members exactly, like a file glob. It starts at the root without a leading `/`: the tools and the subject browser show the absolute path `/Devices/Sonos/Volume`, and the pattern for it is `Devices/Sonos/Volume`. A member is a property, a method or an attribute, so `Devices/Sonos/Volume` is one property and `Devices/Sonos/Play` one method. Only `*` and `**` are wildcards:

| Pattern | Matches |
|---------|---------|
| `Devices/Sonos/Play` | That one member |
| `Devices/Sonos/*` | Every member of that subject; `*` alone is one segment |
| `Devices/Sonos/**` | The subject's members and everything below them; `**` is zero or more segments |
| `Devices/Kitchen/Lights` | The property that holds the kitchen's lights, not the lights themselves |
| `Devices/**/Volume` | Every `Volume` at any depth under `Devices` |
| `Devices/Light*/IsOn` | `IsOn` of `/Devices/LightA`, `/Devices/Lights` and so on |
| `Line/Machines[*]/**` | Every item of a collection or dictionary and everything below it; `Machines[CNC*]` works too |
| `**/TurnOn` | Every member named `TurnOn`, wherever its subject is; `**/Set*` every member whose name starts with `Set` |
| `**` | Every member, the same as no `paths` |

To cover a subject, end the pattern with `/**`, or with `/*` for its own members only. A pattern that names a subject, such as `Devices/Kitchen`, matches at most the property that holds it, and nothing when the subject is an entry of a folder, such as a device in `/Devices`; the role's `Warning` points this out. A `deny` of `read` on a property that holds subjects, such as `Devices/Kitchen/Lights`, hides those subjects and everything below them, unless a subject is also held through another property the role may read. To deny their members wherever they are reached, also deny `Devices/Kitchen/Lights/**`. A pattern that starts with `/`, or has an empty segment from a doubled or trailing `/`, makes the role fail to compile. A pattern that can match no member, one that ends with an index like `Line/Machines[CNC1]`, makes the role fail to compile with a hint to add `/**` or `/*`.

A pattern `**/Name` selects a member by its name alone: a method by the name `list_methods` shows, such as `**/TurnOn`, and a property by its name, such as `**/Volume`. It does not depend on where a subject is, so it also applies to a subject that is reachable by several paths or none, and combined with `types` or `tags` it selects a member of those subjects wherever they are, as `light-operator` above does. Use it rather than a path when the location does not matter, especially in a `deny`.

An attribute is named by its property's name followed by `@` and its own name, such as `Devices/Pump/Temperature@Unit`, as the tools show it under its property, and the metadata of a property by `Devices/Pump/Temperature@HomeBlaze:Metadata` and that of a subject by `Devices/Pump/HomeBlaze:Metadata`. So `**/Temperature@HomeBlaze:Metadata` selects the metadata of every `Temperature`, `**/HomeBlaze:Metadata` the metadata of every subject and `**/*HomeBlaze:Metadata` all metadata, as the tag `metadata` does. These names do not depend on a value, so a rule on metadata applies to its first write as well. The [library documentation](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/authorization.md#path-patterns) has the complete pattern rules, including subjects with several paths. For a subject whose paths cannot all be listed, a `deny` matches every member that one of its patterns could match there, such as every member for `Devices/**`, so give such a rule another selector, or end its patterns in a name rather than `**`, when you can; a `**/Name` pattern is not affected.

### Writing Rules in JSON

- A rule is an object with the arrays `paths`, `types`, `tags` and `actions`. Only `actions` is required.
- Action names and tags compare ignoring case. Role names, types and path patterns compare exactly.
- An unknown property, such as `path` instead of `paths`, makes the file unreadable rather than widening a rule: it then loads as a plain JSON file without roles, and agents that name its roles get "Role '...' is not defined.".

---

## Actions

| Action | In the tools |
|--------|--------------|
| `read` | `browse` and `search` list, and `get_property` reads, the property or subject only with `read`. `list_methods` and `$methods` list a method only with `read` on it, `$title` and `$icon` are given only with `read` on the title and the icon when they are members of the subject, such as a derived title, and so is the `title` of a page or notes in `search_markdown` results, and `invoke_query` and `invoke_operation` report a method without it as "Method not found: ...". Page expressions, `search_markdown` notes, `SearchMetadata` matches and the children `GetOrder` names need it as well |
| `write` | `set_property` writes the property, else "Property is not writable: /path. The access policy does not allow it.". `SetMetadata` needs `write` on the metadata member of its target, else "Metadata of 'path' is not writable. The access policy does not allow it.", and `SetOrder` on the metadata member of its folder, else "Metadata of '/path' is not writable. The access policy does not allow it." |
| `execute` | `invoke_query` and `invoke_operation` run the method, else "Query 'Name' is not permitted. The access policy does not allow it." or "Operation 'Name' is not permitted. ...". The Markdown tools run `ReplaceText`, `ReplaceContent` and `CreateMarkdownFile`, and `search_markdown` searches a page only with `execute` on its `ReadRawContent` |
| `history` | `get_property_history` reads the history of the property, else "History is not available: /path. The access policy does not allow it." A path the roles do not allow to read gives "Path not found: /path" |
| `edit` | `edit_markdown` and `write_markdown` change a page, and `invoke_operation` runs **Replace Content** and **Replace Text**, only with `edit` on the page's `Content` (as well as `execute` on the operation), else "This page is not editable. The access policy does not allow it.". `edit` allows the text and the [layout blocks](ai-agents.md#editing-page-layout), never another block. A new page from `create_markdown` takes text only |

A subject the roles hide gives "Subject not found." in the method and Markdown tools, "Path not found: ..." in `get_property`, and "No subject at '...' in this storage." in `SetMetadata`. `GetOrder` of a folder leaves it out, and so do the `order` in the metadata of a folder as `get_property`, `browse`, `search` and page expressions show it and the property `ChildOrder` of a folder, which holds the same order, as page expressions show it, `SearchMetadata` does not find a folder by the name of such a child in its `order`, and an order in `SetOrder` or in the `order` of `SetMetadata` that names it is refused as a name that is no child, and the refusal names only the children the tools list. A layout block that a page edit adds or changes and that refers to such a subject is refused as one that "leads to no existing subject". `list_types`, `update_memory` and the web tools do not touch the graph and are not affected. `create_markdown` can still tell that a hidden child has a name, see [Known Limits](#known-limits).

---

## System Rules

These deny rules apply to every agent and to `/mcp`, whatever the roles allow:

| Deny | Actions | Keeps clients from |
|------|---------|--------------------|
| Members tagged `secret` | `read`, `write`, `history` | Reading or changing passwords and API keys |
| Members tagged `configuration` | `write` | Changing the settings of devices, services and agents through `set_property` |
| Members tagged `requires-confirmation` | `execute` | Running an operation that a person must confirm, such as unlocking a door |
| Members tagged `requires-user-interface` | `execute` | Running an operation that needs a user interface, such as a dialog |
| Agents (`IAgentPrincipal`) | Every action | Reading, starting, resetting or changing agents, including themselves |
| `Authorization` and `Role` | Every action | Reading or granting themselves roles |

They cannot be changed, because each closes a way for a client to gain more than its roles grant: a secret would leak, a configuration write could change an agent's `AllowedTools` or a device's address, a confirmation would be bypassed, and an agent that reaches agents or the roles could raise its own permissions. A deny always wins, so no role, `everything` included, lifts them.

- **Confirmation first**: an operation that requires confirmation is refused with "'Name' requires confirmation by a person and cannot be called through MCP; run it from the HomeBlaze UI.", which names the actual reason. `list_methods` marks such methods with `requiresConfirmation`.
- **Effects of operations**: the rules decide about members, not about what an operation does. An operation may still change configuration as part of its work, such as **Set Speed** of the sample motor setting `TargetSpeed`, so grant `execute` on operations as carefully as `invoke_operation`.
- **OPC UA server**: a started OPC UA server is an anonymous read-write gateway over the graph that ignores roles: every OPC UA client that reaches its port reads and writes what the server exposes below its `Path`, whatever the roles of an agent or `/mcp` client hide. Starting it is an `execute` of its operation **Start**, which requires confirmation, so only a person starts it from the HomeBlaze UI. Whoever starts it decides about this access for every OPC UA client.

---

## One Authorization Subject

Only one `Authorization` subject may exist. The create dialog offers the type only while there is none. Agents and `/mcp` clients cannot create an `Authorization` or a `Role`: they create and change only Markdown pages, whose write rules refuse every added block except layout blocks. A second one can still appear, for example from a copied or restored file. Then:

- neither is used, and each, with each of its roles, shows the status "Only one Authorization subject is allowed; remove the others. Custom roles are unavailable until then.",
- the built-in roles keep working,
- an agent that names a custom role is denied everything with "Invalid roles: Role 'light-operator' is unavailable: Only one Authorization subject is allowed; ...", until one of them is removed.

---

## Agents

Each agent has the setting `Roles`, a list of role names:

```json
{
  "$type": "HomeBlaze.AI.Agents.LlmAgent",
  "name": "Light Assistant",
  "providerPath": "/Services/ClaudeCli",
  "roles": ["light-operator"],
  "allowedTools": ["browse", "search", "get_property", "list_methods", "invoke_query", "invoke_operation"]
}
```

- **Default**: `["operator"]`, for a new agent and for a file without the setting, so `AllowedTools` is the gate of such an agent; `"roles": null` gives no roles. Restrict an agent with `reader` or a custom role.
- **Edit form**: the Roles section offers the built-in roles and the custom roles. A name that is no role, such as a removed custom role, shows as an error chip that can be removed, and so does a custom role that exists but cannot be used, such as one whose name breaks the rule for names, with the reason as its tooltip. At least one role is required, as an agent without roles is denied everything.
- **Settings tab**: lists the roles, and the reason when the agent is denied everything.
- **When it applies**: each tool call takes the policy of the agent's roles when it starts and decides the whole call with it, so a change of the roles or of `Authorization.json` applies to the next tool call, also within a running turn and on the agent MCP route of the Claude CLI provider. The tools a turn offers, its `AllowedTools`, and the "Invalid roles" status are taken when the turn starts.

### Invalid Roles

When the roles cannot be used, the agent shows the status Error with "Invalid roles: " and the reason, such as:

- "No roles are assigned.", for a `Roles` list left empty or set to null in the file,
- "Role 'light-operator' is not defined.", for a name that is no built-in or custom role,
- "A role name is empty.",
- why a custom role does not compile, see [Custom Roles](#custom-roles),
- "Role '...' is unavailable: ...", for a role whose name breaks the rule for names or while [several Authorization subjects](#one-authorization-subject) exist.

Turns still run, but every tool call is denied, so the agent can tell you what it cannot do. The status is checked again when the agent starts, when its settings are saved, after each turn and when a role or the `Authorization` subject changes, so it follows an edit of `Authorization.json` without waiting for a turn.

---

## External MCP Clients

Clients of `/mcp` use the role `everything` with the system rules, and `McpServer:ReadOnly` still applies, see [Configuration](configuration.md#mcpserver). They therefore reach every subject and, unless the server is read-only, edit the text and the layout blocks of pages, but cannot read secrets, write configuration, run operations that require confirmation, reach agents, or read or change the `Authorization` subject and its roles. As for agents, `SetMetadata` refuses a call whose arguments do not have the shape of the method with a description of the arguments, and refuses as a missing one the metadata of a property or subject that the tools do not list. A property that the tools do not list, such as a configuration property without `[State]`, gives "The subject has no property '...'.", and a subject that the tools do not list, such as one of an excluded type, gives "No subject at '...' in this storage." A role per client is not available yet.

---

## Watch Paths

The state a background run receives from the agent's `WatchPaths` is read with the agent's roles, as the tools read it, so the state of agents and whatever else the roles hide stays out. A watch path that the roles hide as a whole appears in the background message with the error of a path that does not exist, which points to a watch path the roles do not cover; below a watched subject, what the roles hide is left out. A change the agent's tools do not show starts no background run either, so the timing of runs does not tell when a hidden value changes.

---

## Page Expressions

When an agent or an `/mcp` client reads a page through the tools, a page expression renders only a property that is readable for the tools at its path: the property, every property on its path and every subject on the way readable. Anything else renders empty, as a secret does, and `ReadEvaluatedContent` with `includeSourcePaths` leaves out its path. So an expression below a branch the roles hide, such as `{{ /Devices/Cameras/Door/IsOpen }}` for a role that denies `read` on `Cameras`, renders empty although `IsOpen` itself is readable. Unlike the tools, an expression may read a member the tools do not list, such as a derived title, when its roles allow it. A value map that an expression applies with `map:` must be readable as well: one the roles hide gives "Cannot resolve map: name", as a missing one does.

For an agent the policy comes from its roles; for `/mcp` clients it is `everything` with the system rules, so an expression over the state of an agent renders empty for them. The check applies to queries, such as `ReadEvaluatedContent`, which evaluate pages. An operation runs without it, so the change handlers, renders and background work it starts are not restricted by the caller's roles. Pages that people open in the browser are not checked.

---

## Known Limits

- **Derived properties**: a rule on a derived property applies to that property, even when it is computed from properties the roles do not allow to read. Deny the derived property as well.
- **Denies with paths**: a deny with `paths` decides by where a subject is, which has limits; where the location does not matter, select with `types`, `tags` or a `**/Name` pattern instead.
  - A subject held more than once in one collection or dictionary, such as one light at two keys, is matched only through its first place (#931), so a deny written for the other key does not apply to it. Use a pattern that covers both keys, such as `Devices/Kitchen/Lights/**`.
  - When the paths of a subject cannot all be listed, a deny with paths matches every member one of its patterns could match there, so it may deny more than it names, see [Path Patterns](#path-patterns).
  - If the fallback context of a subject that a property still holds is removed, the registry can miss that parent (#917), and a deny with paths does not apply through it.
  - A deny with paths applies where a subject is now, so moving a subject out of a denied branch would escape it. Agents and `/mcp` clients cannot move one: `set_property` refuses properties that hold subjects, and the Markdown tools only create text-only pages and change the text and the layout blocks of existing pages, so they never move or add a block other than a layout block.
- **Raw page source**: `ReadRawContent`, and so `search_markdown` and the Markdown tools, show the non-secret configuration values of the blocks of a page, even of subjects the roles hide. `ReadEvaluatedContent` evaluates only the expressions in the text and shows the blocks as written as well. Hide such pages from the agent with a `deny` of `read` on their paths.
- **Names taken in a folder**: `create_markdown` and `invoke_operation` **Create Markdown File** refuse a name that a child the roles hide already uses, or that a file the storage does not load already uses. So an agent with `execute` on it can find out, by trying a name, that something with that name exists in a folder it can read. To keep a name secret, deny `execute` on `CreateMarkdownFile` of that folder.
- **History of removed properties**: `get_property_history` reads only the history of a path that resolves, so the history of a removed device is not available to agents and `/mcp` clients. The history of a resolved property is read under the path it is recorded with, whichever spelling of the path the client used.
- **Subjects with only secrets**: a subject whose only members other than attributes are secrets has no readable member, so it is hidden from every agent and `/mcp` client, as is a subject the roles deny every member of.
- **Page addresses**: `browse` and `search` give a subject with a page its address as `$url`, which is built with the shallowest path of the subject. When a member or subject on that path is hidden, `$url` is left out, so it names nothing hidden, even when the subject is readable for the tools at another path, such as a subject that is also held below a hidden branch.
- **Roles changed while they are read**: when an edit or a reload changes the roles while they are compiled, they are read once more; when that fails as well, custom roles are unavailable for that one call, and the next call reads them again.

---

## Related Documentation

- [AI Agents](ai-agents.md) - The agents and their `AllowedTools`
- [Configuration](configuration.md#mcpserver) - The external MCP server
- [Security Design](../architecture/design/security.md) - The design of graph authorization
