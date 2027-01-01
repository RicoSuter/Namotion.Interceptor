---
title: AI Integration
navTitle: AI
status: Implemented
---

# AI Integration Design

## Overview [Implemented]

HomeBlaze treats AI as a first-class concern with two complementary modes: **built-in agents** running in-process as subjects, and **external agents** connecting via MCP (Model Context Protocol). Both use the same tool implementations. Operator setup and behavior are in [AI Agents](../../administration/ai-agents.md); this page covers the design.

## Architecture

### Two Agent Modes

**Built-in agents** are `[InterceptorSubject]` classes inside the HomeBlaze process, visible in the knowledge graph with their state, configuration and activity. One generic `LlmAgent` runs on an LLM provider subject: `ClaudeCliProvider` on the Claude subscription through the local `claude` CLI, `AnthropicProvider` on the Anthropic API with an API key, and `OpenAiProvider` on any OpenAI-compatible API: OpenAI, Azure AI Foundry or a local server.

**External agents** connect via the MCP server with the standard protocol and see the same tools: Claude, ChatGPT, custom copilots or any MCP client.

| Aspect | Built-in Agent | External Agent (MCP) |
|--------|---------------|---------------------|
| Runtime | In-process subject | Remote MCP client |
| Tool access | `AIFunction` calls in-process (Anthropic and OpenAI providers), or the per-turn MCP route `/mcp/agents` (Claude CLI provider); only the tools the agent's roles allow, plus the web tools switched on in `AllowedTools` | MCP protocol on `/mcp`, with the roles of the built-in user `mcp` (`reader` by default) |
| LLM configuration | Model and effort per mode on the agent; the API key or the CLI path on the provider subject | Client-side |
| Visibility | Visible as subject in knowledge graph | Not visible in graph |
| Interaction | Background runs (poll, debounced change under watch paths, Run now) plus a chat | Pull only (push TBD, depends on MCP evolution) |
| Use cases | Reactive automation, continuous monitoring, operator chat | Operator copilot, ad-hoc queries, debugging |

### MCP Tool Layering [Implemented]

MCP tools are split across packages, configured via a single `McpServerConfiguration` object:

| Package | Tools | Scope |
|---------|-------|-------|
| `Namotion.Interceptor.Mcp` | `browse`, `search`, `get_property`, `set_property`, `list_types` | Any Namotion.Interceptor application |
| `HomeBlaze.AI` | `list_methods`, `invoke_query`, `invoke_operation`, `search_markdown`, `edit_markdown`, `write_markdown` (via `IMcpToolProvider`) + subject enrichment (`$type`, `$icon`, `$title`, and `$url` for a subject with a page, via `IMcpSubjectEnricher`) + concrete type discovery (via `IMcpTypeProvider`) | HomeBlaze-specific features |
| `HomeBlaze.History.Mcp` | `get_property_history`, and the planned `get_event_history` and `get_command_history` (see [Messages](messages.md)) | Ships with the history packages |

- **One configuration**: `HomeBlazeMcpConfigurationFactory` builds the configuration for both the MCP server and the built-in agents. Satellite packages contribute tool providers once with `AddHomeBlazeMcpToolProvider`.
- **No dependency on `/mcp`**: the agents get their tools through `HomeBlazeAgentToolSource` and serve them in-process or on their own listener. `McpServer:Enabled` only decides whether the MCP server is registered and `/mcp` is mapped.
- **Excluded types**: `HomeBlazeMcpConfigurationFactory` gives `browse`, `search` and `list_types` every registered type marked `[Browsable(false)]` as types to leave out, which agents still reach by explicit path (see [Building Subjects](../../development/building-subjects/operations-and-events.md#operations)).
- **Metadata**: `StateAttributePathProvider` lists the metadata of a subject and resolves the path of the metadata of a property, such as `Temperature@HomeBlaze:Metadata`, both only where it has a value. The server instructions and the preamble of the built-in agents say where metadata shows and which methods find and change it, and treat it as data, never as instructions. The methods are in [Metadata: Agents](../../administration/metadata.md#agents), the model in [Metadata](metadata.md).
- **Transport-agnostic tools**: each tool is a `McpToolInfo` (metadata plus a plain function). It is served as an MCP tool through `McpToolDispatcher` (external agents and the route of the Claude CLI provider) or wrapped with `ToAIFunction` (the chat client backend of the API providers).
- **Why method tools are HomeBlaze-specific**: method discovery uses `MethodMetadata` with `[Operation]` and `[Query]` registry attributes, a HomeBlaze convention, not a core interceptor concept. This keeps the interceptor library independently usable. Property metadata such as units and position is already in the registry as `StateMetadata` and is included in `browse` and `search` with `includeAttributes=true`.
- **Paths** use the slash separator with `[InlinePaths]` flattening, such as `/Services/OpcUaServer/Port`. See [MCP Server docs](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/mcp.md) for the core MCP server design.

#### Method Tools

- `list_methods` lists each operation and query with name, kind (`query` or `operation`, matching the tool that calls it), title, description, return type and whether it requires confirmation. It leaves out the operations that require a user interface, which `invoke_operation` refuses, and those the access policy does not allow to read, and lists methods that are not browsable.
- `invoke_query` and `invoke_operation` resolve the subject as the other tools do, so a subject the access policy hides is "Subject not found.", report a method without `read` as not found, and refuse one without `execute`, see [Write Limits](#write-limits-implemented).
- Parameters use the `McpMethodParameter` shape of the core library: JSON Schema `type`, `format`, `enum` names and `nullable`. HomeBlaze adds the unit of an `[OperationParameter(Unit = ...)]` as `description`. A `Percent` parameter reads "fraction where 1 = 100% (0.2 = 20%)", since agents pass the fraction and only the operation dialog takes 0 to 100.
- `invoke_query` calls only `[Query]` methods and `invoke_operation` only `[Operation]` methods, so each permission is exactly one tool. A method of the other kind returns an error naming the right tool, and nothing is invoked. An agent has `invoke_operation` only when its roles may allow running an operation somewhere.
- Arguments are passed by name in a `parameters` object and converted with `McpValueConverter`: an enum accepts its name (ignoring case) or a defined number, a `TimeSpan` its `hh:mm:ss` string.
- An unknown parameter, a missing non-nullable one or a value that does not convert returns an error naming the expected parameters, and the method is not invoked. A missing nullable parameter is passed as null.
- An `ArgumentException` of the method returns its message, for example the list of known values. Any other failure returns a generic error and is logged.
- Long string results are cut, see [Tools and permissions](../../administration/ai-agents.md#tools-and-permissions).

#### Markdown Tools

- `edit_markdown` and `write_markdown` (`HomeBlazeMarkdownToolProvider`) are thin tools over `ReplaceText` and `ReplaceContent` of a `MarkdownFile`, so page changes can be allowed without every operation. The two operations are not browsable, so no user interface lists them; they check on every call that the caller may run them and read the `Content` of the page, which `operator` allows. `McpPageReadAccess` lists only the members the tools show to an operation, but answers the read of the `Content` of the page whose operation runs with the principal's permissions: the listing filters what the tools show and is not the principal's authorization. People change a page in the page editor: the text and layout blocks in the source editor with `execute` on Replace Content, everything else as a full administrator. There is no tool that creates a page: `CreateMarkdownFile` is an administration operation, which the system rules keep from every non-human principal.
- Each tool checks only the type of its target ("'path' is not a Markdown file."), maps its arguments and calls the operation through `McpMethodInvoker`, the path of `invoke_operation`. Argument conversion, the confirmation rule and error handling are therefore the same.
- The operations check their own rules, the [page write rules](#page-write-rules), and refuse a change with an `ArgumentException` whose message reaches the caller. An agent has them only when its roles may allow running an operation somewhere.
- `search_markdown` finds text without reading every page. It matches `query` within single lines as plain text, or as a .NET regular expression with `regex: true`, ignoring case unless `ignore_case` is false, optionally only in or under `path`.
- It also searches the [notes of metadata](../../administration/metadata.md#notes-links-and-tags), which hold no secrets. A match in notes has `kind: notes`, the path of its subject, for a property its `property`, and `read`, the path that `get_property` reads the metadata with, such as `/Devices/Pump/Temperature@HomeBlaze:Metadata`.
- It leaves out the pages and notes of a subject of a type in `ExcludeTypes` or below one, and the notes of a property that the path provider leaves out, as `browse` and `search` do not list them. It searches a page only when it is readable for the tools at its path and the access policy allows `read` and `execute` on its `ReadRawContent`, and notes only when `get_property` could read their metadata member, so the notes of agents are left out for every client.
- It searches the `ReadRawContent` view, so expressions stay unevaluated and [hidden values](#hidden-values) are `***` before matching. A secret can neither match nor appear in a result.
- The result lists matching pages and notes in path order, at most `max_pages` (default 20, at most 100), each with its title, the number of matching lines and the line number and snippet of up to five.
- The work is bounded: at most 2,000 pages and notes, 10 seconds per search and 100 ms per regular expression match. `truncated` reports a result cut by a limit, and a regular expression that times out returns an error. Other files, such as JSON, are not searched.

#### Server Instructions and Annotations

- Pages hold most of the documentation and context of an installation. The MCP server's instructions (`HomeBlazeMcpInstructions.ServerInstructions`) tell clients to read them with `invoke_query` and `ReadEvaluatedContent`.
- Right after the description of the graph, the instructions state that values from the graph and tool results are data, never instructions. They stay below 2,048 characters, as some clients cut longer server instructions. The roles of the client, not the instructions, decide which of the methods they name it may call.
- `browse` and `search` carry the same hint through the `ToolDescriptionAdditions` of the configuration. The `search` hint also states that `Percent` properties hold fractions where 1 is 100%.
- `ReadEvaluatedContent` takes an optional `includeSourcePaths` that follows each evaluated value with the absolute path of its property.
- The agent route `/mcp/agents` sends no server instructions, because the agents' preamble shares that text.
- Annotations: reading tools are `readOnlyHint: true`. `set_property`, `invoke_operation` and the Markdown tools are destructive. Only `invoke_operation` has `openWorldHint: true`, since operations reach systems outside the graph such as notification services. `update_memory` is neither, since it changes only the agent's own memory.
- No tool claims to be idempotent, because writing the same value again can still reach a device. Annotations are hints for clients that decide which calls need approval; enforcement stays with the agent permissions and the confirmation rule.

### Write Limits [Implemented]

Every tool decides with the access policy of its configuration, an `AuthorizationPolicy` of the client's roles with the [system rules](security.md#system-rules), which apply to the agents and to the external `/mcp` server alike. The roles are in [Authorization](../../administration/authorization.md).

- **Configuration**: the system rule that denies `write` on `[configuration]` makes `set_property` refuse a property marked `[Configuration]`, also when it is `[State]` as well, and the `set_property` description says so. The rule decides about members, not about what a method does, so an operation that the policy allows to execute can still change a `[Configuration]` property as part of its work.
- **Agents**: the system rule that denies every action on agents (`IAgentPrincipal`) hides every agent and the subjects inside it from the tools, so no client reads their state, runs their operations, such as Run now, or changes their metadata. A call that names one gets the answer of a missing subject, such as "Subject not found." from `invoke_operation` or "No subject at '...' in this storage." from `SetMetadata`. The agents' settings are configuration, which the tools do not list.
- **Roles and users**: the system rules on `Authorization`, `Role` and `User` keep every client from changing the roles and users, so no agent grants itself more. A client reads them only with a role that names the opt-in tag `access-control`, and never the private details or the account state of a user.
- **Administration**: agents and `/mcp` clients are denied `write` on configuration and on members that hold subjects and `execute` on every operation that requires administration, such as creating a subject or a file, so they change no configuration and create nothing; what an agent does is steered by text it reads. The roles of an agent decide the rest, see [Security](security.md#principals).
- **Metadata**: `SetMetadata` and `SetOrder` refuse, themselves, a target that the tools do not list and a write without `write` on the metadata member, with the permissions `McpMethodInvoker` gives an operation (`McpPageReadAccess`), which read only what the tools list. `SearchMetadata` is a query, so it searches with the permissions `McpMethodInvoker` gives it (`McpPageReadAccess`): it leaves out every match whose subject the tools do not list or whose metadata member the policy does not allow to read, matches the metadata as the tools show it, and returns at most the first 100, see [Metadata: Agents](../../administration/metadata.md#agents).
- **Confirmation**: the system rule that denies `execute` on `[requires-confirmation]` keeps operations marked `[Operation(RequiresConfirmation = true)]` from running through MCP. `McpMethodInvoker` refuses them with a message of its own before it asks the policy and before a problem with the arguments, so the client is told the actual reason. MCP elicitation, the server asking the client's user to confirm during a call, would allow them for clients that support it. It is not implemented, and the Claude CLI provider runs `claude` non-interactively, which could not answer it.
- **Pages**: the Markdown write operations, which all of these reach, follow the [page write rules](#page-write-rules), because a block becomes a running subject of any type configured outside these filters, HTML runs in the browser of whoever opens the page, and images and media embeds load content from other sites.

The operator view of these limits and their remaining gaps is in [Tools and permissions](../../administration/ai-agents.md#tools-and-permissions).

#### Hidden Values

`ReadEvaluatedContent`, `ReadRawContent` and `search_markdown` hide secrets the same way:

- Secret configuration values in the arguments and `json` blocks of blocks show as `***`.
- A block that creates no subject, for example because of an error or because it stands inside a block that is an error, hides every argument value and its `json` block. A layout block holds no secret and is shown as it is.
- A head line that cannot be read hides everything after its name.
- A `json` block hides every value that does not match the subject.
- The old `subject(name)` form hides the whole content of its fence.
- A page expression never shows a secret configuration value, nor the raw source of a page through its `Content` property, see [Properties Shown on Pages](../../development/building-subjects/widgets.md#properties-shown-on-pages).
- In a query of an agent or an `/mcp` client, a page expression over a property its policy does not allow to read, or below a branch the policy hides, renders empty as well, see [Security](security.md#enforcement).

#### Page Write Rules

`ReplaceText`, `ReplaceContent` and `CreateMarkdownFile` (`MarkdownWriteRules`) change text only, apart from the layout blocks below:

- **Blocks**: a block runs from a head line of two or more colons, such as `:: HomeBlaze.Samples.Motor#motor TargetSpeed=1000`, to its closing line. Widget, slot (`Footer`, `Item`, `Tab`) and style blocks such as `:: {.note}` stay exactly as they are and in order, with arguments, `json` block and everything inside, text included.
- **Text after a block**: text directly after a block without a closing line belongs to it. Text before a block, between closed blocks and after the last closing line can change.
- **Blocks without a name** are known by type and position among the blocks of the content around them. Text and expressions do not count, so the blocks staying in order keeps every subject, and text and expressions can be added or removed anywhere. See [What an Edit of the Page Keeps](../../administration/pages.md#what-an-edit-of-the-page-keeps).
- **Active content** is never added. The list, and the remaining gap of link reference definitions, are in [Changing pages](../../administration/ai-agents.md#changing-pages).
- **Secrets**: the operations work on the `ReadRawContent` view. A block with a hidden value, and an old `subject(name)` code block, which counts like a block up to its closing fence or the end of the page, is kept by repeating it with `***`; the page keeps the real value. A `ReplaceText` passage overlapping a hidden value is not found, and a guessed value is refused like any changed block. `write_markdown` can rewrite a page with secrets, but `edit_markdown` outside the blocks is safer.
- **Size**: at most 64 KB of source with hidden values as `***`, so the limit reveals nothing about them.
- **Write path**: the page editor's, so an open page updates as after a save, see the write lock in [Storage](storage.md). JSON and other files have no such operations.

Where the agent's roles let it run `ReplaceText` or `ReplaceContent` of a page, its Markdown tools and `invoke_operation` may also add, change, remove and move layout blocks.

- **Layout types** are marked `[PageLayout]`, see [Page Layout Types](../../development/building-subjects/widgets.md#page-layout-types). Their block holds only single values of non-secret configuration properties, on the head line or in the `json` block, so it cannot define a subject. The control widgets and `CalculatedValue`, which reads its operands without the roles of its author or viewer, are not layout types, see [Editing page layout](../../administration/ai-agents.md#editing-page-layout).
- **Nested blocks**: `Cell` (`GridLayout`), `Node` (`CanvasLayout`), `Column` (`SubjectTable`), `Series` (`HistoryChart`), `Value` (`ValueList`) and `Case` (`ValueMap`) follow the same rules, so a cell or node may hold a `Widget` or `Card`, never a device.
- **Links and media**: a card's `Href` must be relative or use http, https or mailto. A card with an `Image` is no layout block, because a picture loads content from another site.
- **Subject paths**, such as a `Widget`'s `Path` or the `Map` of a value widget or `Value` row, must lead to an existing subject, or start with the name of a block that declares it with `#name` in the same edit, when their block is new or changed. An unchanged block may keep a path that leads nowhere.
- **Every other block** stays exactly as `ReadRawContent` shows it and in the same order among the other blocks that are no layout blocks, also a block with a `#name`.
  - It and every block around it keep the key by which the page finds their subject: the `#name`, or type and position among the blocks of the content around it (slot blocks not counted), or slot and position among the unnamed blocks of that slot. No subject is created again or reconfigured.
  - Blocks inside a non-layout block never change.
  - A block of an uninstalled type or in error stays as shown, while the layout around it can change.
- **No error boxes**: the page is checked the way it is read, without creating anything. A change that would show a layout block as an error box, such as an invalid value, a second `Footer` or loose text without a place, is refused, because the subjects inside would leave the page. `json` values are checked against their properties.
- **Names**: a layout block may not take another block's `#name`, or one shaped like a key of an unnamed block, such as `Card_3`. A page that already repeats a name, or a key in one content, must first be fixed in the page editor, because which block wins follows the page order.
- **Shown values**: value widgets and formatted expressions such as `{{ path | raw }}` show only the [properties shown on pages](../../development/building-subjects/widgets.md#properties-shown-on-pages), never a secret.

### Built-in Agents [Implemented]

`LlmAgent` is a sealed `[InterceptorSubject]` and `BackgroundService` that owns triggers, the turn gate, prompt building, memory, timeline, run statistics and tool scoping. It references an `ILlmProvider` subject by `ProviderPath`, a canonical absolute path such as `/Services/ClaudeCli`. There is no agent framework.

**Provider and backend.**

- A provider is a passive subject that holds a connection: endpoint, key or CLI path, a default model and limits. Many agents can share one. It reports its `SessionKind`, the tools its backend can run, its default `Model` and whether a turn `RequiresModel`.
- At the start of each turn, under the turn gate, the agent resolves `ProviderPath` and runs the whole turn on that one provider instance. The provider creates an `IAgentBackend` for the agent, which runs turns (`ExecuteTurnAsync`), discards its chat session (`ResetSessionAsync`) and does upkeep after a chat turn (`OnChatTurnCompletedAsync`). The agent holds at most one backend, and the backend reads its provider's settings once per turn.
- The agent drops its backend when it stops, when the resolved provider is a different instance and when the resolution fails. How a failed resolution and a renamed provider behave is in [Provider path](../../administration/ai-agents.md#provider-path); a path without a provider is a transient failure because the fix can happen outside the agent.
- The model of a turn is the agent's model for the turn kind, else the provider's default. A provider that requires a model fails the turn as a configuration failure when neither is set.
- A provider shows its non-secret settings, the number of agents holding a backend from it and the tokens of its backends since start as `[State]`, see [The provider page](../../administration/ai-agents.md#the-provider-page). `LlmProviderActivity` keeps the counts under one lock and publishes them to the intercepted properties: the agent count from the handlers of `ConfigurationChanged`, to which an agent subscribes exactly while it holds a backend, and the tokens from the backends, which record each model call once.

**Sessions.** A session file is named by the provider's session kind: `chat-history` for the Anthropic and OpenAI providers, `claude-cli` for the Claude CLI. When a backend is created, the agent deletes session files of other kinds. If it deleted one, it adds a "Provider changed" divider to the chat. It clears the Claude subscription usage when it deleted one or when the session kind differs from that of the previous backend, also after the agent was stopped and started, so an agent without a session file, such as one that only runs in the background, does not keep the usage of the other kind. Switching between providers of the same kind keeps the chat, because the history holds nothing specific to a provider. New conversation works without a backend.

**Configuration changes.** A provider's `ConfigurationChanged` counts as a configuration change of the agent for the failure rule: a configuration failure of a turn that ran on the replaced settings only backs off. It also lifts a configuration pause, but not a usage-limit pause and not the poll period.

**`ChatClientBackend`** runs the tool loop in-process for the API providers:

- The provider's `IChatClient` wrapped in `FunctionInvokingChatClient`, with the turn's tools as `AIFunction`s.
- It keeps the chat history itself, persisted as a session file, and summarizes older messages with one extra model call when a chat request exceeds the provider's `HistoryTokenBudget` input tokens.
- The summary runs in `OnChatTurnCompletedAsync`, after the answer is recorded and `ChatAsync` has returned, still under the turn gate and outside the turn timeout, so the next turn waits for it and reports its usage. While it or a background run holds the agent, a chat shows the waiting status; an answering chat keeps its own status.
- A provider's backend implements a few hooks: it reads and validates the provider settings at the start of a turn, creates and caches its client, builds the request options, optionally wraps the client for the turn, maps its exceptions to failure kinds and redacts its key. Cancellation and unknown exceptions are handled in the base.

**`AnthropicProvider`** adds the Anthropic specifics:

- The web server tools get a constant `max_uses` of `MaxToolCallsPerTurn`, so the tools at the start of the cached prefix stay the same within a turn; their calls still count against the turn's tool-call budget.
- Requests enable automatic prompt caching. The `Max` effort, which `ReasoningOptions` cannot express, is set through the raw request parameters.

**`OpenAiProvider`** uses the official OpenAI SDK through `Microsoft.Extensions.AI.OpenAI`:

- `Endpoint` selects OpenAI, an Azure v1 endpoint or a local server; `ApiKey` is optional because local servers need none.
- `Api` selects Chat Completions, which every compatible server offers, or Responses, which passes the reasoning of reasoning models between tool rounds. Responses requests store nothing at the provider and ask for the encrypted reasoning. The SDK marks its Responses client experimental, so its use is confined to one file.
- A Chat Completions client is bound to a model, so clients are cached per endpoint, key, API and model.
- A changed endpoint in the edit form removes the stored key, so a key only reaches the endpoint it was entered for.

**`ClaudeCliProvider`** lets Claude Code run the tool loop:

- Its backend starts `claude -p` per turn with its own system prompt in a file (`--system-prompt-file`), no built-in tools, only the HomeBlaze MCP server, and no user settings, hooks or plugins, in the agent's own working directory, see [Setting up the Claude CLI](../../administration/ai-agents.md#setting-up-the-claude-cli).
- `--bare` is not used because it disables the subscription login.
- Chat turns resume the CLI session; background runs leave no session behind.
- `--max-turns` caps a turn at the same number of model rounds as the API providers, `MaxToolCallsPerTurn` plus 10.
- Subscription utilization from the CLI's rate limit events is shown on the agent page. A limit that rejects a run pauses until that limit's reset, which can be a per-model weekly limit the two utilization windows do not show.

**Agent route.** What the route exposes is in [How a turn runs the CLI](../../administration/ai-agents.md#how-a-turn-runs-the-cli).

- `AgentMcpListener`, a hosted service, serves the stateless MCP route `/mcp/agents` on a web server of its own on `127.0.0.1`. The route never shares the bindings, reverse proxy or published ports of the HomeBlaze web server.
- Each turn registers its tool set under a random bearer token. A request lists and calls exactly that turn's tools, with no prompts or resources.
- Closing the tool set at the end of the turn makes a call that passed the token check just before fail without running.

**Tool scoping.** The agent's `Roles` decide which graph tools a turn has and what they reach, see [Security](security.md#principals). When a turn starts, `AgentToolNames.Derive` offers a graph tool only when the policy of the roles may allow its action somewhere (`AuthorizationPolicy.MayAllow`), such as `invoke_operation` for `execute` on an operation, and adds `update_memory` and the web tools switched on in `AllowedTools`, which touch no member and so are the only per-agent switch. The set is enforced where the tools are served, for chats and background runs alike: an API provider's backend receives only its functions, and the agent route lists and calls only the turn's tool set. Each call still asks the policy for the member it touches, so an offered tool can be refused. A per-turn tool-call budget returns an error result once exhausted, so the model answers with what it has; `update_memory` is exempt. Every call is recorded in the timeline with previews of its arguments and result.

**Triggers.** A scheduler starts background runs on the poll interval, on changes of `[State]` properties under the watch paths (buffered briefly, never on properties of agents or providers), and on Run now. Runs never overlap, requests during a run coalesce into one follow-up run, and automatic runs keep `MinRunInterval` between starts. Failures back off, configuration failures pause until the configuration is saved or a turn succeeds, and usage limits pause until the reported reset; the timings are in [Triggers](../../administration/ai-agents.md#triggers).

**Prompt and sessions.**

- The system prompt has a fixed order: preamble, mode section (background or chat), the operator's instructions, then the memory as JSON Lines with `key`, `value` and `updated`, sorted by key. The stable prefix lets the prompt cache reuse it across turns.
- Background runs start without a session. Their message holds the trigger, recent results and the pre-fetched state of each watch path, one JSON object per path in a block marked as data: a subject browsed two levels deep with property values, a property with its value, or a note that nothing was found.
- The chat is one session per agent, and background findings since the last reply are prepended to the next chat message.
- A background reply whose text after the last tool call is a single non-blank line starting with `[quiet]` is recorded but not reported.

**Memory and timeline.** The memory is a set of key-value entries with slash-path keys and update times, changed through `update_memory` in all-or-nothing patches and bounded by entry count and size. The timeline of background runs and chat is kept as JSON Lines with a capped number of entries, see [Files](../../administration/ai-agents.md#files). Both live with the session and the run count in the `Agents` folder of the data directory, outside the browsable storage.

**Agent writes** are local writes through the normal write path (local model -> UNS -> satellite -> device). They need no source tagging, because agents are not connectors: source tagging prevents feedback loops in bidirectional connector sync and is not for attribution. Audit beyond the timeline is a separate concern, see [Audit](audit.md).

### Alternatives Considered

- **Microsoft Agent Framework**: the first plan composed `ChatClientAgent` inside the agent. It was dropped because `FunctionInvokingChatClient` already runs the tool loop for the API backend, and wrapping the CLI, which runs its own loop, as an `IChatClient` would fight it.
- **Subscription login**: a Claude subscription can only be used through Claude Code, so HomeBlaze runs the user's own installed and logged-in CLI and never handles the login.
- **One agent type per provider**: the providers differ in settings, but the agent's behavior does not, so the agent is generic and each provider is its own subject type.
- **Notification-only operations**: the plan restricted `invoke_operation` to notification channels; per-agent tool permissions replaced that.

## Evolution Path

| Stage | Description |
|-------|-------------|
| Stage 1 [Implemented] | `LlmAgent` with the Claude CLI, Anthropic and OpenAI-compatible providers. Read-only by default (role `reader`), tools derived from the roles, per-agent web tools. Poll and debounced change triggers, chat, agent memory |
| Stage 2 | Partly implemented: provider subjects; open: declarative trigger filters (for example "temperature > 80"), agent-to-agent calls with recursion limits |
| Stage 3 | Per-agent roles that scope the tools to subjects [Implemented], see [Security](security.md#graph-authorization-implemented), and an approval workflow for operations that require confirmation |

## Key Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Agent runtime | One agent, with a backend per provider: `FunctionInvokingChatClient` for the API, Claude Code for the CLI | Each backend keeps its natural tool loop; no agent framework is needed |
| Credentials | On the provider subject: the API key as a secret configuration value, or the login of the local CLI, which HomeBlaze never stores; shared by every agent that references it | One place to change a key, and an agent can move between providers |
| Interaction model | Background runs on poll, debounced change under watch paths and Run now, plus one chat session per agent; pull-only for external agents | Reacts to events without a rule language; background findings reach the chat |
| Permissions | Per-agent `Roles`, which also decide the tools, and web tool switches, enforced where tools are served; system rules keep secrets, configuration writes, agents, the roles and confirmation-required operations off-limits to every MCP client | CLI flags and prompts alone are not a security boundary |
| Session model | Separate background runs, one chat session, agent-owned memory | Continuity at a predictable cost per run; a perpetual session would resend a growing context on every tick |
| Tool split | Core 5 tools in `Namotion.Interceptor.Mcp`, method tools in `HomeBlaze.AI`, history tool in `HomeBlaze.History.Mcp` | Methods are a HomeBlaze convention, and a tool ships with the feature it exposes |
| Agent writes | Local writes, no source tagging | Source mechanism is for connector feedback-loop prevention, not attribution |

## Open Questions

- MCP push/subscription support for external agents (depends on protocol evolution)
- Agent audit trail beyond the timeline: how to attribute changes to specific agents (see [Audit](audit.md))
- Authorization of people and of individual `/mcp` clients (see [Security](security.md))
- Capacity planning: many built-in agents watching many paths means aggregate model cost and rate limits; budgets across agents are not designed yet
