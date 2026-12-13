---
title: Authorization
navTitle: Authorization
---

# Authorization

HomeBlaze decides who may do what with two built-in roles, custom roles with allow and deny rules, a few opt-in tags, one setting "Administrator" for people and a table of fixed system rules. The model is open by default and narrowed with deny rules: the built-in roles cover every member except those with an opt-in tag, and a custom role adds what it allows and takes away what it denies. The design is in [Security Design](../architecture/design/security.md).

The whole model on one page:

- **[Principals](#principals-and-actions)**: people who sign in, visitors who are not signed in (the built-in user `anonymous`), the built-in [AI agents](ai-agents.md), the [automations](automation.md#authorization) and the clients of the external `/mcp` endpoint (the built-in user `mcp`).
- **[Actions](#actions)**: `read`, `write`, `execute` and `history`.
- **[Built-in roles](#built-in-roles)**: `reader` and `operator`.
- **[Administrator](#administrator)**: a setting of a user, which counts only for signed-in people and is never conferred by a role.
- **[Custom roles](#custom-roles)**: allow and deny rules that select members by path, type and tag, and include other roles.
- **[Opt-in tags](#opt-in-tags)**: `unfiltered`, `agent-chat` and `access-control` keep a few members closed until a role names the tag.
- **[Five rules](#five-rules)** say how these combine, and the **[system rules](#system-rules)** apply on top of every role.
- **[Narrowing checklist](#narrowing-checklist)**: what a role with deny rules also needs.

On this page:

- The model: [Principals and Actions](#principals-and-actions), [Built-in Roles](#built-in-roles), [Administrator](#administrator) and what counts as [administration](#administration), [Custom Roles](#custom-roles) with [rules and selectors](#rules-and-selectors), [editing a role](#editing-a-role) and its [preview](#previewing-a-role), [Opt-in Tags](#opt-in-tags), [Five Rules](#five-rules), [System Rules](#system-rules) and the [Narrowing Checklist](#narrowing-checklist)
- [Role Recipes](#role-recipes): the [starter roles](#starter-roles), page editing, chatting with agents, reading logs and events, reviewing roles and users, household members, guests, a wall tablet, MCP clients and vehicles
- [Signing In](#signing-in): the first start, the empty password of `admin`, initial passwords and recovery with `--reset-admin`
- [People and Users](#people-and-users): the user operations, which only full administrators run, [names](#names), display names and the built-in users
- [One Authorization Subject](#one-authorization-subject): what happens with two
- [Agents](#agents): the `Roles` setting, the tools they give, the "Invalid roles" status and [who may chat with an agent](#who-may-chat-with-an-agent)
- [Automations](#automations): the `Roles` of an automation
- [Anonymous and MCP](#anonymous-and-mcp): the roles of signed-out visitors and of `/mcp` clients, the `mcp` key, and how [clients send it](#connecting-mcp-clients)
- [Watch Paths](#watch-paths), [Page Expressions](#page-expressions) and [Remote Access](#remote-access)
- [Changes From Earlier Builds](#changes-from-earlier-builds): what replaces the removed roles and actions
- [Known Limits](#known-limits) and the [follow-ups](#follow-ups)

---

## Principals and Actions

A principal is whoever acts. Its roles decide what it may do, and its kind decides which [system rules](#system-rules) apply:

| Principal | Roles | System rules |
|-----------|-------|--------------|
| A person who signs in | The roles of their user, see [People and Users](#people-and-users), and the setting "Administrator", see [Administrator](#administrator) | Those of people, or of administrators with the setting |
| A visitor who is not signed in | The roles of the built-in user `anonymous`, none by default, see [Anonymous and MCP](#anonymous-and-mcp) | Those of visitors |
| A built-in [AI agent](ai-agents.md) | Its setting `Roles`, `reader` by default, see [Agents](#agents) | Those of agents, automations and `/mcp` clients |
| An [automation](automation.md#authorization) | Its setting `Roles`, none by default, see [Automations](#automations) | Those of agents, automations and `/mcp` clients |
| A client of `/mcp` | The roles of the built-in user `mcp`, `reader` by default | Those of agents, automations and `/mcp` clients |

Roles also hide: a subject or property the roles do not allow to read is treated as if it did not exist, in the browser and in the tools alike.

### Actions

A role allows one or more of the actions below, and every action needs read, see [Five Rules](#five-rules). In the browser the same actions decide what a person sees and may do, see [What the Browser Checks](#what-the-browser-checks). The column shows what each action means in the tools of agents and `/mcp` clients.

| Action | In the tools |
|--------|--------------|
| `read` | `browse` and `search` list, and `get_property` reads, the property or subject only with `read`. `list_methods` and `$methods` list a method only with `read` on it, `$title` and `$icon` are given only with `read` on the title and the icon when they are members of the subject, such as a derived title, and so is the `title` of a page or notes in `search_markdown` results, and `invoke_query` and `invoke_operation` report a method without it as "Method not found: ...". Page expressions, `search_markdown` notes, `SearchMetadata` matches and the children `GetOrder` names need it as well |
| `write` | `set_property` writes the property, else "Property is not writable: /path. The access policy does not allow it.". `SetMetadata` needs `write` on the metadata member of its target, else "Metadata of 'path' is not writable.", and `SetOrder` on the metadata member of its folder, else "The order of the children is not writable, as the metadata of the folder is not." |
| `execute` | `invoke_query` and `invoke_operation` run the method, else "Query 'Name' is not permitted. The access policy does not allow it." or "Operation 'Name' is not permitted. ...". The Markdown tools run `ReplaceText` and `ReplaceContent` only with `execute` on them, and `search_markdown` searches a page only with `execute` on its `ReadRawContent`. `edit_markdown` and `write_markdown` change a page, and `invoke_operation` runs **Replace Content** and **Replace Text**, with `execute` on the operation and `read` on the page's `Content`, else "This page is not editable. The access policy does not allow it.", also before a passage is searched, so the refusal tells nothing about the text. They change the text and the [layout blocks](ai-agents.md#editing-page-layout), never another block |
| `history` | `get_property_history` reads the history of the property, else "History is not available: /path. The access policy does not allow it." A path the roles do not allow to read gives "Path not found: /path" |

A subject the roles hide gives "Subject not found." in the method and Markdown tools, "Path not found: ..." in `get_property`, and "No subject at '...' in this storage." in `SetMetadata`. `GetOrder` of a folder leaves it out, and so do the `order` in the metadata of a folder as `get_property`, `browse`, `search` and page expressions show it and the property `ChildOrder` of a folder, which holds the same order, as page expressions show it, `SearchMetadata` does not find a folder by the name of such a child in its `order`, and an order in `SetOrder` or in the `order` of `SetMetadata` that names it is refused as a name that is no child, and the refusal names only the children the tools list. A layout block that a page edit adds or changes and that refers to such a subject is refused as one that "leads to no existing subject". `list_types`, `update_memory` and the web tools do not touch the graph and are not affected.

---

## Built-in Roles

The built-in roles are defined in code, always available and cannot be changed. Their names are reserved. They are listed first below the `Authorization` subject, each with its `Description` and its rules, and with "Rename" and the Delete button disabled and no "Edit" pencil, see [Adding, Renaming and Deleting Roles](#adding-renaming-and-deleting-roles). The tab "Roles" of the edit dialog of a role describes them below "Includes" as well.

| Role | Allows |
|------|--------|
| `reader` | `read` and `history` on every member; `execute` on `query`; the [unfiltered queries](#unfiltered-queries) are left out, as every member with an [opt-in tag](#opt-in-tags) |
| `operator` | All `reader` allows, and `write` on every member and `execute` on `operation`, including editing page text and layout |

Neither covers a member with an [opt-in tag](#opt-in-tags), such as the members of the `Authorization` subject, its roles and users or the chat of an agent. The [system rules](#system-rules) apply to both, so neither ever reads a secret, writes configuration or a member that holds subjects, or runs an operation that requires administration. For agents, automations, `/mcp` clients and visitors who are not signed in they also never run an operation that requires confirmation or reach an agent. Neither makes its holder an administrator, see [Administrator](#administrator).

- **`reader`** reads every member, also one without a marker, such as a derived title, a property without `[State]` or `[Configuration]` and non-secret configuration. The tools list only state, but such a value reaches a client through page expressions. Read on operations lets `list_methods` list them without allowing them to run.
- **`reader`** is the role of a new agent, of an agent file without `roles` and of the built-in user `mcp`.
- **`operator`** allows every write and every operation that the system rules leave. **Replace Content** and **Replace Text** of a Markdown page are operations as well, so `operator` changes the text and the layout blocks of pages, see [What the Browser Checks](#what-the-browser-checks) and [Changing pages](ai-agents.md#changing-pages); the starter role [`no-page-editing`](#no-page-editing) takes that away. Whoever may edit a page can place text that agents with broader roles read and act on, see [Narrowing Checklist](#narrowing-checklist). Whoever gives an agent `operator` decides that it may act and change pages. For a person it is the household role: read, write state and run operations, but change no configuration.
- The built-in roles are broad on purpose; narrow a person or an agent with a custom role, see [Role Recipes](#role-recipes).

---

## Administrator

"Administrator" is a setting of a user. It shows in the pane of the user, and only a full administrator sets or clears it, with the operation "Set Administrator", see [People and Users](#people-and-users). It is not a role, and no role makes anybody an administrator. A **full administrator** is a signed-in person with the setting whose account and roles can be used:

- **Signed-in people only**: the setting counts only for a person who signed in. The built-in users `anonymous` and `mcp` cannot have it, and agents, automations and `/mcp` clients never administer, see [Administration](#administration).
- **Read for every request**: the setting is read from the user store for every request and every open page, never from the cookie, so setting or clearing it applies to the open sessions of the person at once, as a change of their roles does.
- **The same gates as roles**: a user that an administrator locked, a session whose user no longer exists and a person who must change their password first get nothing, the setting included. A person whose roles cannot be used, such as one that names a role that is not defined, gets nothing either, as every principal with such roles: another full administrator repairs their roles, or `--reset-admin` does, see [Recovery](#recovery).
- **Allowed everything**: a full administrator is allowed every action on every member, members with an [opt-in tag](#opt-in-tags) included, except what the system rules deny to everyone: reading secrets and their history, and writing the `Authorization` subject, roles and users, which change only through their operations. A person with the setting and no roles is a full administrator.
- **A deny always wins**: the roles an administrator holds as well can only narrow this, with their deny rules, see [Five Rules](#five-rules). An administrator who locks themselves out with their own roles, such as with a role that denies `read` on the users, recovers with `--reset-admin`.
- **The last administrator**: removing or locking the last unlocked user with the setting, or clearing their setting, is refused, also for themselves, see [People and Users](#people-and-users).

The seeded user `admin` has the setting and no roles, see [First Start](#first-start), and `--reset-admin` gives it the setting and clears its roles.

### Administration

Changing configuration can run code or point the application at its own data, such as the CLI path of an LLM provider, the connection string of a storage or the instructions of an agent. HomeBlaze therefore treats configuration as administration: administration is ordinary actions on members that the [system rules](#system-rules) reserve for full administrators, `write` on configuration and on the members that hold subjects, such as the children of a folder, and `execute` on the operations that carry the tag `administration`. Operations that grant power or change what the application is carry this tag and run only for a full administrator: `Create` and `Create Markdown File` of storages and folders, `Run Now` of agents, adding and removing plugins, renaming and forgetting clients, `Install update` of the installation, blocking and allowing the internet access of a FRITZ!Box client, `Apply Raspberry Pi Defaults` of a GPIO subject, `Start` of an OPC UA server and of an OPC UA client, `Start Pairing` and `Start Removing Device` of a Z-Wave hub, `Set Configuration Parameter`, `Remove Failed Device` and the edit dialog of a Z-Wave device, `Set ICP Max Current`, `Reboot` and `Update Firmware` of a Wallbox charger, `Set Speed` of the sample motor, which sets its configured `TargetSpeed`, and every operation of `Authorization`, `Role` and `User`.

Only a full administrator administers, see [Administrator](#administrator): managing users, changing configuration, creating and deleting subjects, editing pages beyond text and layout blocks, editing other files, the other administration operations, role definitions, and the roles and key of `anonymous` and `mcp`. Agents, automations and `/mcp` clients never administer, whatever their roles say: what an agent does is steered by text it reads, such as pages and device values, and an automation acts unattended.

### What the Browser Checks

- **Saving configuration**: writing a configuration property is administering it, decided by one rule wherever it is written. Saving configuration in the edit dialog of a subject requires `write` on every configuration member of the subject, also those the save does not change, before anything is applied, which means a full administrator. A control on a page, such as a switch, slider or select bound to a configuration property, is enabled only for a person who may administer that property and is disabled with "Your roles do not allow this." for everyone else, such as an `operator`. A control bound to a property that is neither configuration nor holds subjects requires `write`.
- **Editing a subject** with the "Edit" pencil of its pane or in the editing modes of its page requires a full administrator with `write` on every configuration member of the subject, so a subject without configuration members cannot be edited this way. Files follow the rule below. A subject without configuration members whose edit dialog changes other members, such as a role, has an edit operation instead: the pencil shows to a person who may run it while it is enabled, and the dialog saves only by running it, which is decided as any operation, see below. A subject with configuration members requires this on all of them also when it has an edit operation.
- **Creating a subject** in a folder runs its `Create` operation, which requires administration. **Deleting a subject** requires a full administrator with `write` on the member of its parent that holds it, such as the children of its folder.
- **Editing a Markdown page** means its text and its layout blocks, decided by `execute` on its **Replace Content** and **Replace Text**, which `operator` allows, and `read` on its `Content`; both operations check this on every call, also when the page editor saves. The page editor also needs `read` and `execute` on its **Read Raw Content**, whose text it then shows: secret values show as `***` and stay unchanged, and the editor saves through **Replace Content** and refuses any change of another block. Full editing, including blocks that create or configure subjects, the raw file and the inline editor on the page and its dialogs (adding, moving, deleting and configuring blocks, and editing text in place), saves the raw file and requires a full administrator with `write` on the member of its folder that holds it, checked again on every save, so clearing the setting "Administrator" stops an editor that is open. Editing any other file, such as a JSON file, requires the same, as such a file has no member of its own content. A secret typed in plaintext into these editors is moved to `Secrets.json` when the file is saved, and the editor then shows its `$secret:` reference, see [Configuration](configuration.md#data-folder), so only a full administrator stores a secret through a file. The operations **Replace Content** and **Replace Text** of a page are not listed in the browser and are decided the same way for people, agents and `/mcp` clients; visitors who are not signed in never run them.
- **Operations** require `execute`; an operation that requires administration runs only for a full administrator. An operation that requires confirmation asks first, and a person may run it through its dialog. An operation that is not browsable, such as **Set Metadata** or **Replace Content**, is not listed, but a button configured with its path runs it when the roles allow it: `[Browsable(false)]` only hides an operation, and the roles decide who may run it.
- **Metadata and the order of a folder** require `read` and `write` on the metadata member, as for agents. The operations **Set Metadata** and **Set Order** check this themselves for whoever runs them, also through a button configured with their path: they refuse a subject the caller may not read, and a property they may not read, as a missing one, and accept in an order only the children the caller may read, while the other children keep their places, see [Metadata](metadata.md#agents).
- **Reading** hides what a person's roles do not allow to read. Navigation, the subject browser, search, the path picker and a page only show subjects the person may read, and a control or widget that is configured with a path the person may not read renders as if the path did not exist. A file of a storage, such as a picture of a page under `/files/`, is served only when the person or visitor may read the file, and is otherwise answered with 404, as a missing file is. The `order` in the metadata of a folder and its property `ChildOrder`, as a page expression shows them, name only the children the person may read. History charts require `history`.
- **Users** are listed in the subject browser to full administrators, and to people with a role that names `access-control`, within the limits of the [system rules](#system-rules). Only full administrators change users, through the user operations in the subject browser, see [People and Users](#people-and-users).
- **Agents**: the chat, the timeline, the activity and the memory of an agent show, and the memory saves, only for a person who may run its chat operation, checked again on every message and every save, see [Who May Chat With an Agent](#who-may-chat-with-an-agent). The settings tab shows the roles and the graph tools they give, the web tools, the instructions, the watch paths and the provider only to a person who may read them. Creating an agent and changing its settings require a full administrator, so nobody else can give an agent roles, and so do creating and changing an LLM provider, which holds the API key, the endpoint or the CLI path.

These checks are made where the application changes something, not in every component. A person may write a secret through a masked input but never read it back. A plugin that assigns a property directly bypasses the checks of the UI: plugin code runs in-process with full trust, and installing plugins requires a full administrator.

---

## Custom Roles

Custom roles are stored in the authentication database, next to the users, and are shown below the one `Authorization` subject, each role as a subject reachable at the path of the `Authorization` subject followed by the role name, such as `/Authorization/light-operator`. Only a full administrator adds, edits, renames and deletes them, in the subject browser: the operation "Add Role" of the `Authorization` subject adds a role, the operation "Rename" of a role renames it, the Delete button of its pane deletes it, and the edit dialog of a role edits its rules. The roles are not part of any file of the data folder, so a backup of the data folder alone does not hold them, see [Installation](installation.md#data-folder). Roles and users are never written by hand.

### The Authorization Subject

HomeBlaze adds the `Authorization` subject as `Files/Authorization.json` to the root storage on the first start, so that the roles and users can be edited. Its file holds nothing but its type. If it was deleted, it is added again at the next start. The dialog "Create" offers the type, in the group "System", only while no `Authorization` subject exists, see [One Authorization Subject](#one-authorization-subject).

### Adding, Renaming and Deleting Roles

Select the `Authorization` subject in the subject browser. Its pane lists the roles under "Roles", the built-in roles first and then the custom roles, and has the operation "Add Role"; the subject has no edit dialog. The pane of a custom role, titled with its name, has the operation "Rename", the "Edit" pencil and the Delete button, and shows the `Status` and `Warning` of the role, see [Status and Usage](#status-and-usage). The pane of a built-in role shows its rules and its `Description`, has no "Edit" pencil, and disables the Delete button and "Rename", which says "Built-in roles cannot be edited, renamed or deleted." as tooltip. Only a full administrator runs these operations; others see them disabled, and the Delete button shows only to a full administrator.

To add a role:

1. Click "Add Role" in the pane of the `Authorization` subject. Its dialog describes what adding a role does to the names in use, see [Roles That People, Agents and Automations Use](#roles-that-people-agents-and-automations-use).
2. Type the name into the field "Name".
3. Click "Execute". The role is saved at once. It has no rules yet, so it allows nothing; open it to add rules, see [Editing a Role](#editing-a-role).

To rename a role:

1. Click "Rename" in its pane. Its dialog first describes what a rename does to the names in use, see [Roles That People, Agents and Automations Use](#roles-that-people-agents-and-automations-use).
2. Type the new name into the field "Name".
3. Click "Execute" to rename the role, or "Cancel" to keep it. The role keeps its rules and is saved at once.

To delete a role, click the Delete button in its pane. The confirmation names the role and describes what a deletion does to the names in use, see [Roles That People, Agents and Automations Use](#roles-that-people-agents-and-automations-use); click "Delete" to delete the role, or "Cancel" to keep it. The role is deleted at once and the pane of the role closes.

The name is checked when "Execute" is clicked. An invalid name changes nothing and shows "Add Role failed with an error." or "Rename failed with an error." with the reason:

- It is not empty, else "Enter a name.". Spaces around it are removed.
- It follows the rule for [names](#names), else "The role name is not valid." with the rule.
- It is not the name of a built-in role, else "The name 'reader' is reserved for a built-in role.".
- No other custom role has it, else "A role named 'garden' already exists.". A rename to the same name changes nothing.

A change is saved in the authentication database before the roles below the `Authorization` subject show it, so a refused change leaves everything as it was.

"Rename", and "Save" in the [edit dialog](#editing-a-role), refuse a role whose name is not valid or that does not compile with the roles it includes, such as an include of a role that does not exist or that includes this one, and change nothing, also when nobody holds the role. Only the role and the roles it includes are checked, so a role that does not compile does not block changes of other roles. A status that does not come from the role itself, such as several `Authorization` subjects or a graph that is not loaded, shows above the tabs of the dialog but does not block them.

"Rename", the Delete button and "Save" in the edit dialog do not overwrite a change of the role by someone else since its pane or dialog was opened. "Rename" and the Delete button then change nothing and fail with "The role is not part of an Authorization subject. It may have been deleted.", as every change of the roles shows them anew. The edit dialog shows "The role 'light-operator' changed since you opened it." and no longer accepts changes; close the dialog, open it again and repeat the change. A change of another role meanwhile does not affect them. "Add Role" of an `Authorization` subject that was deleted after its pane was opened fails with "The Authorization subject is not part of the graph. It may have been deleted."; open the subject again in the subject browser.

### Roles That People, Agents and Automations Use

Users, agents, automations and the custom roles that include a role name it. A rename keeps them working, a deletion is refused while they use it:

- **Rename**: the role keeps its rules and its assignments. The users, the agents, the automations and the roles that include it take over the new name at once, so the old name is free afterwards. Every agent and automation in the graph that names the role, running or not, gets the new name and its file is saved. When the file of such an agent or automation cannot be saved, "Rename" fails with a message that says the role was renamed and names each of them; it uses the new name until the next start, and its file keeps the old name until it is saved. Another role, an agent or an automation that names a name later, such as a role that is added under the old name, gets the rules of the role of that name.
- **Delete**: the Delete button is refused while a user, an agent or an automation in the graph, running or not, names the role: the error dialog says "Delete failed with an error." and "The role 'light-operator' is used by users, agents or automations; remove it from them first."
- **Never a broken principal**: a save, rename or deletion that would make the roles of any user, agent, automation or the built-in users fail to compile, or name a role that does not exist, is refused with the reason, and so is a change that would take the last full administrator away, see [People and Users](#people-and-users). One broken role therefore never leaves an administrator without access.
- **Includes**: a custom role that includes a deleted role shows the status "Role '...' includes 'light-operator', which is not defined." and cannot be used until its includes are changed. A deletion that would leave a role in use in that state is refused, as it would break the principals that use that role.

### Status and Usage

The property panel of a role shows these values:

- **`Status`**: why the role cannot be used, or empty. "The name 'reader' is reserved for a built-in role." for the name of a built-in role, where agents naming `reader` keep the built-in role; "The role name is not valid." with the rule for a name that breaks the rule for [names](#names); or why the rules do not compile, such as "Role 'light-operator' includes 'readers', which is not defined.", "Action 'run' of role 'light-operator' is not a known action.", "Tag 'operations' of role 'light-operator' is unknown; the tags are state, configuration, ..." or "Path pattern '/Devices/**' of role 'light-operator' starts with the path separator '/'; patterns start at the root, so remove the leading separator.".
- **`Warning`**: hints about rules that likely do not do what they say, or empty; the role stays usable. "Path pattern 'Devices/Kitchen' names a subject, not a member, and matches nothing; use 'Devices/Kitchen/**' for the subject and everything below it, or 'Devices/Kitchen/*' for its members." for a pattern without a wildcard that names an entry of a folder. The patterns are checked against the graph when the roles change, so a subject that appears later is found at the next change of a role. The edit dialog of the role shows above its tabs the warning the role would have with its unsaved changes; it and the field "Paths" of a rule card check a pattern against the current graph while you edit, see [Rule Cards](#rule-cards).

Role names compare exactly, see [Names](#names). A saved change applies to the next tool call of each agent, also within a running turn, and to the open pages of people at once, as a whole: nobody gets a part of the changes of one save.

### Rules and Selectors

A rule has three selectors and a list of actions. It applies to an action on a member when the action is listed and every selector that is not empty matches. Within one selector, any value may match.

| Selector | Matches when |
|----------|--------------|
| `paths` | A pattern matches the path of the member, or, for a pattern `**/Name`, the member's name wherever it is, see [Path Patterns](#path-patterns) |
| `types` | The subject is of a type or implements an interface with that full name, such as `HomeBlaze.Abstractions.Devices.Light.ILightbulb`. A name without its namespace, such as `ILightbulb`, makes the role fail to compile, so it never silently matches nothing. |
| `tags` | The member has every listed [tag](#tags). For "any of these tags", write one rule per tag |

A role has the rules of the roles it includes as well, built-in or custom, transitively, and they combine as the [Five Rules](#five-rules) say; a role cannot undo a deny of a role it includes, so reusable roles should mostly allow. An allow rule covers a member with an [opt-in tag](#opt-in-tags) only when its tags name that tag.

A subject is readable for the tools when at least one of its members is readable and, on at least one way from the root, the properties that hold it are readable. A `deny` of `read` on a branch therefore hides its subjects, unless they are also held outside it, for example for an agent that may operate everything but the cameras:

```json
"household": {
  "includes": [ "operator" ],
  "deny": [ { "paths": [ "Devices/Cameras/**" ], "actions": [ "read", "write", "execute", "history" ] } ]
}
```

A role that does not include `reader` must also allow `read` on the properties that hold subjects along the way, for example with a rule on the tag `subjects`, or everything below the root is hidden.

#### Tags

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
| `administration` | An operation marked `RequiresAdministration`, which only a full administrator runs, see [Administration](#administration): one that grants power or changes what the application is, such as `Create` of a storage, `Run Now` of an agent, adding or removing a plugin or any operation of `Authorization` and `User`; it also has `operation` |
| `access-control` | Every member of the `Authorization` subject, of its roles and of its users. An [opt-in tag](#opt-in-tags) |
| `unfiltered` | A method marked `IsUnfiltered`, such as `Get Recent Logs` and `Get Recent Events` of the host system, which also has `query`. An [opt-in tag](#opt-in-tags); see [Unfiltered Queries](#unfiltered-queries) |
| `agent-chat` | Every member of an agent that is not configuration: the chat, `New Conversation`, `Run Now`, `Last Analysis`, the status and activity values and the metadata of the agent. An [opt-in tag](#opt-in-tags) |

A member can have several tags, such as a property that is both `[State]` and `[Configuration]`. A tag that is not in this table makes the role fail to compile, so a misspelled tag in a `deny` cannot silently match nothing.

#### Path Patterns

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

### Editing a Role

Select the role below the `Authorization` subject in the subject browser, such as `light-operator`, and click "Edit", the pencil next to its title, which only a full administrator sees. The dialog is titled after the role, such as "Edit light-operator". Above its tabs it shows the `Status` the role would have once saved as an error when it could not be used, its `Warning` as a warning, both with its unsaved changes, and "Used by N agents and automations", which counts every agent and automation in the graph that names the role, running or not. The status and warning follow the changes in the dialog and the roles saved meanwhile, such as an included role saved by another user; the number is counted again whenever the dialog shows such a change. The tabs are "Roles", "Allow (n)", "Deny (n)" and "Preview". The numbers count the allow and deny rules, and a red mark after a number says that one of those rules is invalid; a red mark after "Roles" says that "Includes" names something that is no role, or a custom role that is unavailable because its name breaks the rule or several `Authorization` subjects exist. It keeps "Save" disabled until the name is removed, except for a custom role that is unavailable only because several `Authorization` subjects exist, which does not block saving.

This builds the role `light-operator`, which switches and dims the lights, except in the bedroom, and otherwise only reads:

1. On the tab "Roles", open "Includes" and select `reader`, so the agent still sees and reads everything else.
2. On the tab "Allow", click "Add rule". A new rule card appears.
3. In the field "Types", type `ILightbulb` and pick `HomeBlaze.Abstractions.Devices.Light.ILightbulb` from the suggestions.
4. In the field "Paths", type `**/TurnOn` and press Enter, then do the same for `**/TurnOff`, `**/Toggle` and `**/SetBrightness`. Each pattern becomes a chip of its own and selects the member of that name wherever the light is, see [Path Patterns](#path-patterns).
5. Under "Actions" of the card, check "execute".
6. On the tab "Deny", click "Add rule", add `Devices/Bedroom/**` to "Paths" and `HomeBlaze.Abstractions.Devices.Light.ILightbulb` to "Types", and check "execute".
7. Check the result on the tab "Preview", see [Previewing a Role](#previewing-a-role). A tag marked "(opt-in)" on a card is covered only when the rule checks it, and the preview says so when it is not.
8. Click "Save". The role is saved into the authentication database and applies at once.

[Role Settings](#role-settings) lists the settings of a role.

#### Rule Cards

The rules are edited on three tabs:

- **"Roles"**: the field "Includes", the roles whose rules this role has as well, built-in or custom. The role itself is not offered. A name that is no role, or a custom role that is unavailable because its name breaks the rule or several `Authorization` subjects exist, shows as a red chip with the reason as its tooltip, which removes like any other chip. An included role whose rules do not compile shows as a normal chip; its error shows above the tabs as the `Status` of the edited role. Below it, under "Built-in roles", `reader` and `operator` are described in one line each, with the note that the system rules apply to every role.
- **"Allow"**: a card per rule whose matches are allowed.
- **"Deny"**: a card per rule whose matches are denied, whichever role allowed them.

"Add rule" below each list adds an empty card, and "Remove" on a card removes that rule. While a list is empty, "No allow rules yet" or "No deny rules yet" shows next to "Add rule". A card has a field for each of the [selectors](#rules-and-selectors) "Paths" and "Types", a checkbox per tag and a checkbox per action:

| Field | Takes |
|-------|-------|
| "Paths" | [Path patterns](#path-patterns) of members, written from the root without a leading `/`, such as `Devices/Sonos/*` or `Devices/**/Volume`, and `**/TurnOn` for a member by its name wherever it is. The search button next to the field, named "Browse Paths" for screen readers, opens "Select Path" with the tree of the subjects and their members: properties, methods and attributes. A secret can be picked, so that a deny rule can name it, but its value is not shown, nor is the value of a record or object that has a secret property by its declared property types; a secret held in a property typed as `object`, an interface or a base type, in a field or in a tuple is not detected and is shown. Pick one and click "OK" to put its pattern into the field: a subject, or a property that holds subjects, comes with `/**` appended, so that the pattern covers everything below it, and any other member comes with its own path, such as `Devices/Sonos/Play`; the root comes as `**`. Edit the pattern, such as to end in `/*` for the subject's own members only, and click "Add". A pattern is checked as you type: an invalid one shows its error under the field, such as "Path pattern '/Devices' starts with the path separator '/'; patterns start at the root, so remove the leading separator.", and one that names an entry of a folder shows the warning of the role's `Warning` below the field, see [Status and Usage](#status-and-usage), and a yellow chip once added. |
| "Types" | Full type names, case-sensitive. While you type, the field suggests the subject types HomeBlaze knows and the device interfaces they implement by full name, such as `HomeBlaze.Abstractions.Devices.Light.ILightbulb` when you type `ILightbulb`; a type that no rule can name, such as a generic one or one in the global namespace, is not suggested. Any other full name can be typed as well; one that matches no known type or interface, such as `HomeBlaze.Abstractions.Devices.Light.ILightBulb`, shows as a yellow chip with the tooltip "No known subject type or interface has this name; check its spelling and case." and can still be saved, for a type of a plugin that is not loaded. A name with whitespace or a comma is rejected with "A type name contains no whitespace or comma; add each type on its own." Any other name is checked as when the role is compiled and rejected with the error of the compile: a name without its namespace, such as `ILightbulb`, with "A rule has the type 'ILightbulb', which is not a full type name; name the type with its namespace, such as 'MyApp.Devices.ILight'.", and likewise a generic type, such as ``System.Collections.Generic.List`1``, a wildcard, such as `HomeBlaze.*`, and a name with an empty segment, such as `HomeBlaze..Light` or one ending in `.`. |
| "Tags a member must all carry" | A checkbox per [tag](#tags): `state`, `configuration`, `secret`, `query`, `operation`, `requires-confirmation`, `subjects`, `attribute`, `metadata`, `requires-user-interface`, `administration`, `access-control`, `agent-chat` and `unfiltered`. An [opt-in tag](#opt-in-tags) is marked "(opt-in)" after its name, as in "agent-chat (opt-in)": an allow rule covers a member with it only when the rule checks that tag. Tags compare ignoring case, so `STATE` from the file checks `state`, and unchecking a tag removes it in every case. A tag in the file that is not one of them shows as a red chip with the tooltip "Unknown tag" and a cross that removes it; saving is refused until it is removed, and the `Status` of the role names it, such as "Tag 'operations' of role 'light-operator' is unknown; the tags are state, configuration, ...". |
| "Actions" | The checkboxes "read", "write", "execute" and "history". At least one is required, else the card shows "Select at least one action." A stored action that HomeBlaze does not know is not shown. The error above the tabs names it, saving is refused, and the role stays unusable until you delete the rule that holds it and create the rule again without that action |

At their top, the tabs "Allow" and "Deny" say "In each field, press Enter, click Add or leave the field to add the typed text.". Each value is a chip below its field:

- **Adding**: press Enter, click "Add" next to the field or leave the field to add the typed text. "Add" is disabled while the field is empty or holds invalid text. A value is added as typed, so "Paths" keeps the commas of a name in a path, such as `Devices/Living room, left/**`. In a field with suggestions, click a suggestion, or choose one with the arrow keys and press Enter. "Save" also adds the text still in a field, so nothing typed is lost.
- **Removing**: click the cross of the chip, or reach it with Tab and press Enter; screen readers name it "Remove" followed by the value. Backspace in an empty field removes its last chip; holding it down removes only that one. Removing the last chip with its cross moves the focus to the field.
- **Invalid text**: an invalid pattern or name is not added. It stays in the field with its error, and "Save" stays disabled until it is corrected or cleared.
- **"any"**: a selector without values shows "any" below its field and matches every value, so a rule with only "Types" applies to every member of every subject of those types.
- **Every member**: a card whose three selectors are all empty, or whose only selector is a path such as `**` that matches every member, shows "This rule applies to every member.", in red on an allow rule and as a warning on a deny rule. The rule can still be saved, but an allow rule then grants its actions on every member of every subject, except members with an [opt-in tag](#opt-in-tags).
- **Deny of one member**: a deny rule with a path that has no `*` and names a property that can hold subjects, such as `Devices/Kitchen/Lights`, shows the warning "Path pattern 'Devices/Kitchen/Lights' matches only that member, not what is below it: the members of the subjects it holds keep their access when reached by their own paths. Use 'Devices/Kitchen/Lights/**' to deny everything below it as well.", once per such path. A deny of `read` on such a property hides the subjects below it from browsing, but their members stay readable when asked for by their paths. A path that names a value, a method or an attribute shows no such warning, as nothing is below it, and neither does a path with a `*` anywhere, a path that names an entry of a folder, which has the warning described under "Paths" instead, or a path that names nothing in the current graph.

"Save" stays disabled, and the tab of the rule shows a red mark after its number, while a rule has no action or a field holds invalid text; it also stays disabled while "Includes" names a role that saving refuses, see [Editing a Role](#editing-a-role).

#### Previewing a Role

The tab "Preview" shows what the role allows on one subject. It uses the role as currently edited, unsaved changes included, together with the roles it includes and the [system rules](#system-rules) of the kind chosen in "Preview as": "Person" (the default), "Agent, automation or MCP client" or "Anonymous". The system rules differ by kind, so a person may be allowed what an agent with the same role is not, such as running an operation that requires confirmation or reading the account state of users; preview as "Agent, automation or MCP client" to see what an agent with only this role gets. The preview shows no administrator, as administration comes from the setting "Administrator", not from a role. The agent tools may hide more (subjects of types they do not list, subjects without a member they show). It changes nothing, and as it lists the members of any subject, only a full administrator sees it.

1. Click the tab "Preview".
2. Choose in "Preview as" whom the role is for.
3. Type the path of a subject into the field "Subject", such as `/Devices/Bedroom/CeilingLight`, or click the search button next to it, named "Browse Subject" for screen readers, pick the subject in "Select Path" and click "OK".
4. Read the line below the field, whether the subject is readable.
5. Read the table of its members, and hover over or click a cell to see why.
6. Change a rule on the tab "Allow" or "Deny" and return; the preview follows the change.

The preview also follows the roles saved meanwhile, such as an included role saved by another user. A subject added or removed while the dialog is open shows once a rule or a role changes, or the subject is chosen again.

The line below the field reads:

- "Readable: the subject has a readable member and a chain of readable links from the root."
- "Hidden: no member is readable."
- "Hidden: the property Children of /Devices/Cameras is not readable.", naming a property on the way from the root that holds the subject and is not readable, such as for a role that denies `read` on `Devices/Cameras/**`.
- "Hidden: no chain of parents leads to the root."

A path that names no subject shows "No subject has this path.". A role that does not compile shows no table, as the dialog shows its error above the tabs, such as "Role 'light-operator' includes 'readers', which is not defined.".

The table has a row per member: the properties, then the methods, then the attributes, named `Property@Attribute`, such as `Temperature@HomeBlaze:Metadata`. Below its name, a row shows the path a [path pattern](#path-patterns) matches the member by, such as `Devices/Sonos/Play`; a click selects the whole path, to copy it into the field "Paths" of a rule. The columns are the [actions](#actions) "read", "write", "execute" and "history". A cell is a green tick when the action is allowed, a red cross when it is denied, and a gray "–" where the action does not apply: a method has "read" and "execute", a property or attribute "read", "write" and "history".

Hovering over a cell shows its explanation, and clicking it shows the explanation below the table, starting with the member and the action. An explanation names the role and the rule that decided:

- "Allowed by reader: allow read, history."
- "Denied by light-operator: deny execute · paths: Devices/Bedroom/** · types: HomeBlaze.Abstractions.Devices.Light.ILightbulb. It overrides light-operator: allow execute · paths: **/TurnOn, **/TurnOff, **/Toggle, **/SetBrightness · types: HomeBlaze.Abstractions.Devices.Light.ILightbulb."
- "Denied by a system rule: deny read, history · tags: secret. It overrides reader: allow read, history."
- "No role allows it."
- "No role allows it (not covered: name the opt-in tag 'access-control' in Tags)." when an allow rule matched the member but does not check its opt-in tag; check that tag under "Tags a member must all carry" on the rule's card, see [Rule Cards](#rule-cards). A denied member shows the denial only, as naming the tag would not change it.

A method that can be executed but not read cannot be used, so its tick under "execute" is yellow, screen readers announce it as "allowed, cannot be used", and its explanation ends with "It cannot be used, as read is denied: A method is listed and run only when it is readable."

For the role `light-operator` above and a light in the bedroom, the row `TurnOn` shows a tick under "read" and a cross under "execute". Clicking the cross shows "TurnOn, execute:" followed by the second explanation: the deny rule for the bedroom removes what the allow rule for the lights granted. For a light in the kitchen the same cell is a tick with "Allowed by light-operator: allow execute · paths: **/TurnOn, **/TurnOff, **/Toggle, **/SetBrightness · types: HomeBlaze.Abstractions.Devices.Light.ILightbulb.".

### Role Settings

A role has these settings, each optional. Roles are added, renamed and deleted with operations, edited in the dialog of each role and stored in the authentication database, see [Custom Roles](#custom-roles):

| Setting | Meaning | In the role dialog |
|---------|---------|--------------------|
| `includes` | The names of built-in or custom roles whose rules this role takes over, transitively | "Includes" on the tab "Roles" |
| `allow` | Rules whose matches are allowed | The tab "Allow" |
| `deny` | Rules whose matches are denied, whichever role allowed them | The tab "Deny" |

- A rule has the lists `paths`, `types`, `tags` and `actions`, the fields of a rule card. Only `actions` is required.
- Action names and tags compare ignoring case. Role names, types and path patterns compare exactly.
- The role `light-operator` built in [Editing a Role](#editing-a-role) includes `reader`, allows `execute` on `**/TurnOn`, `**/TurnOff`, `**/Toggle` and `**/SetBrightness` of every `ILightbulb`, such as a Philips Hue light, and denies `execute` on `Devices/Bedroom/**`, the lights at and below `/Devices/Bedroom`. A light that does not implement `IBrightnessController` has no `SetBrightness`, so that pattern matches nothing there. Give an agent this role with `"roles": ["light-operator"]` in its settings, see [Agents](#agents). Its turns then get `invoke_operation`, which runs only these operations, and no `set_property`, as the role allows no `write`.

---

## Opt-in Tags

Most members are open to the built-in roles and to every allow rule that selects them, and deny rules narrow them. A few members show data that deny rules cannot narrow, such as log entries of every subject, or let whoever uses them act as someone else, such as the chat of an agent. They carry an opt-in tag and stay closed until a role names that tag (automation conditions aside, see [Automations](#automations)): an allow rule covers a member with an opt-in tag only when the rule names the tag in its tags. Naming the path or the type of the member is not enough, and neither is a rule without selectors, so no built-in role covers such a member. Deny rules are not affected: a deny rule matches such a member as any other. A full administrator is allowed these members as every other. A member carries at most one opt-in tag.

| Opt-in tag | Members | Grant |
|------------|---------|-------|
| `unfiltered` | `Get Recent Logs` and `Get Recent Events` of the host system, whose entries are not filtered by roles, see [Unfiltered Queries](#unfiltered-queries) | The starter role `log-reader`: allow `read` and `execute` on the tag `unfiltered`, see [Log Reader](#log-reader) |
| `agent-chat` | Every member of an agent that is not configuration: the chat operation, `New Conversation`, `Run Now`, `Last Analysis`, the status and activity values and the metadata of the agent, see [Who May Chat With an Agent](#who-may-chat-with-an-agent) | The starter role `agent-chat`: allow `read` and `execute` on the tag `agent-chat`, optionally only with the path `Agents/House Assistant/**`, see [Agent Chat](#agent-chat) |
| `access-control` | Every member of the `Authorization` subject, of its roles and of its users: the roles, their rules, the users, their roles, settings and states, for reading | The starter role `security-auditor`: allow `read` on the tag `access-control`, see [Security Auditor](#security-auditor) |

A role that names `access-control` with `read` lets a person, an agent or an `/mcp` client read the roles, their rules and the users, within the limits of the [system rules](#system-rules), see [Security Auditor](#security-auditor). As the members of an agent other than its configuration are opt-in, a custom role that allows `read` only on the tag `state` does not show agents at all: their state values carry `agent-chat`, and their configuration is not `state`.

The rule cards of the role editor mark an opt-in tag "(opt-in)", and the preview says when an allow rule matched a member but did not name its opt-in tag, see [Previewing a Role](#previewing-a-role).

### Unfiltered Queries

A few queries return entries of every subject that they cannot filter by the roles of the caller: `Get Recent Logs` of `Logs` and `Get Recent Events` of `Events` on the host system, see [Recent logs](monitoring.md#recent-logs) and [Recent events](monitoring.md#recent-events). Such a query has the [opt-in tag](#opt-in-tags) `unfiltered` besides `query`, so no built-in role reads or runs it. A role reads and runs it only with an allow rule that names the tag `unfiltered` and the actions `read` and `execute`, such as the starter role `log-reader`, see [Log Reader](#log-reader); a rule that names only its path or type does not cover it. Until then `list_methods` does not list it. It is still a query: `invoke_query` calls it and it asks no confirmation. A full administrator runs it as every other member.

---

## Five Rules

1. **Nothing is allowed until a role, or the setting "Administrator", allows it.** Everything any allow rule of the roles matches is added; naming several roles is the same as one role that includes them all.
2. **A deny always wins, also for administrators.** Everything any deny rule of the roles, or any [system rule](#system-rules), matches is removed, whichever role allowed it, and a role cannot undo a deny of a role it includes. An administrator who locks themselves out with their own roles recovers with `--reset-admin`, which gives `admin` the setting and clears its roles, see [Recovery](#recovery).
3. **Every action needs read.** Nobody writes, runs or reads the history of a member they cannot read, so a rule that allows `write`, `execute` or `history` also needs `read` on the same members, from this rule or another. A subject is readable when it can be reached from the root through readable properties and at least one of its members is readable, see [Rules and Selectors](#rules-and-selectors). Secrets are the exception: nobody reads them, and a full administrator writes one when its subject can be reached through readable properties.
4. **Administration is ordinary actions on members that a system rule reserves for administrators**: writing configuration and the members that hold subjects, and running the operations tagged `administration`, see [Administration](#administration).
5. **The [system rules](#system-rules) apply on top of every role.**

---

## System Rules

The system rules are deny rules that apply whatever the roles allow. The kind of principal selects them, and a deny always wins, so no role lifts them. "Unattended or anonymous" means agents, automations, `/mcp` clients and visitors who are not signed in; "without the setting" means everyone except signed-in people with the setting "Administrator".

| Deny | Actions | Applies to |
|------|---------|------------|
| Members tagged `secret` | `read`, `history` | Everyone |
| Private user details: `Email`, `LastLogin` and `SignInLockedOutUntil` of a `User` | All actions | Without the setting |
| Account state: `MustChangePassword`, `IsLocked` and `HasKey` of a `User` | All actions | Unattended or anonymous |
| Members tagged `access-control` | All actions | Visitors who are not signed in |
| `Authorization`, `Role` and `User` | `write` | Everyone (they change only through their operations) |
| `Authorization`, `Role` and `User` | `execute`, `history` | Without the setting |
| Members tagged `configuration` (including `secret`) | `write` | Without the setting |
| Members tagged `administration` (operations that require administration) | `execute` | Without the setting |
| Members tagged `subjects` (members that hold subjects, such as the children of a folder) | `write` (deleting subjects and files) | Without the setting |
| Members tagged `requires-confirmation` | `execute` | Unattended or anonymous |
| Members tagged `requires-user-interface` | `execute` | Agents, automations and `/mcp` clients |
| Agents (`IAgentPrincipal`) | All actions | Unattended or anonymous |
| **Replace Text** and **Replace Content** of a Markdown page (`HomeBlaze.Storage.Files.MarkdownFile`) | `execute` | Visitors who are not signed in |

- **Agents, automations and `/mcp` clients** are unattended: what they do is steered by text they read or by rules nobody watches run, so a secret or a private detail would leak, a configuration write could change an agent's roles or a device's address, a confirmation would be bypassed, and an agent that reaches agents, roles or users could raise its own permissions.
- **People** may run an operation that requires confirmation through its dialog, and a full administrator writes a secret through a masked input, but nobody reads a secret. Roles, the `Authorization` subject and users change only through their own operations and dialogs, never through `write`, and those operations run, and their history is read, only with the setting "Administrator".
- **Visitors who are not signed in** never read roles or users, also when `anonymous` holds a role that names `access-control`; they never run an operation that requires confirmation, never reach an agent, also when `anonymous` holds a role with the tag `agent-chat`, never edit a page, also when `anonymous` holds `operator`, and can never be given administration.

- **Confirmation first**: for an agent or `/mcp` client, an operation that requires confirmation is refused with "'Name' requires confirmation by a person and cannot be called through MCP; run it from the HomeBlaze UI.", which names the actual reason. `list_methods` marks such methods with `requiresConfirmation`.
- **Effects of operations**: the rules decide about members, not about what an operation does. An operation may still change configuration as part of its work, such as **Run Test** of the sample motor setting `TargetSpeed` for the duration of the test, so grant `execute` on operations as carefully as `invoke_operation`. The writes an operation makes are not checked again.
- **OPC UA server**: a started OPC UA server is an anonymous read-write gateway over the graph that ignores roles: every OPC UA client that reaches its port reads and writes what the server exposes below its `Path`, whatever the roles of a person, an agent or an `/mcp` client hide. The exception is the access control subjects, the `Authorization` subject, its roles and its users, which it never exposes, see [OPC UA](opc-ua.md#opc-ua-server). Its operation **Start** requires administration, so only a full administrator starts it, from the HomeBlaze UI, and decides about this access for every OPC UA client. **Start** of an OPC UA client, which mirrors an external server into the graph, requires administration as well. **Stop** of either needs only `execute`, as it only takes access away. A secured endpoint authenticates OPC UA client applications by their certificates, not people or roles, so a trusted client still reads and writes everything the server exposes.

---

## Narrowing Checklist

A deny rule narrows what the roles of its holder allow, and nothing else. A role with deny rules, such as one that keeps a person or an agent away from the cameras, therefore also needs:

1. **No page editing**: add the starter role [`no-page-editing`](#no-page-editing) when its holders must not steer agents with broader roles. `operator` edits the text of pages, and an agent that reads such a page can act on text placed there with its own roles.
2. **No other text that agents read**: `no-page-editing` closes only the text of pages. Metadata notes (**Set Metadata**, and `write` on the tag `metadata`), writable text state and operations that send text, such as notifications, stay open to `operator`. Deny them as well when its holders must not place text that agents with broader roles read, see [Known Limits](#known-limits).
3. **No chat with broader agents**: do not combine it with [`agent-chat`](#agent-chat) for agents whose roles lack its deny rules, as chatting acts with the agent's roles, see [Who May Chat With an Agent](#who-may-chat-with-an-agent).
4. **No raw source of pages that show what it denies**: **Read Raw Content** of a page shows the non-secret configuration of its blocks, also of subjects the roles hide, and the page editor and `search_markdown` use it. Deny `execute` on `ReadRawContent`, or `read`, on such pages, see [Known Limits](#known-limits).

Then check the role on the tab "Preview" as each kind of principal that holds it, see [Previewing a Role](#previewing-a-role).

---

## Role Recipes

Roles are assigned to people with the operations "Add User" and "Set Roles", see [People and Users](#people-and-users), and to agents with their setting `Roles`, see [Agents](#agents). Build custom roles as in [Editing a Role](#editing-a-role).

### Starter Roles

A fresh installation starts with five custom roles, because no built-in role covers what they allow. They are saved as if an administrator had created them, so they are ordinary custom roles: edit, rename or delete them. They are saved at the start only when no custom role exists at all, so an installation with any custom role gets none added and none of its roles touched, and one whose custom roles were all deleted gets them again at the next start. When one of them does not exist, create it as its recipe describes.

| Role | Rule | Recipe |
|------|------|--------|
| `page-editor` | Allow `read` and `execute` with the types `HomeBlaze.Storage.Files.MarkdownFile` and the paths `**/ReplaceText` and `**/ReplaceContent` | [Page Editor](#page-editor) |
| `no-page-editing` | Deny `execute` with the same types and paths | [No Page Editing](#no-page-editing) |
| `agent-chat` | Allow `read` and `execute` with the tag `agent-chat` | [Agent Chat](#agent-chat) |
| `log-reader` | Allow `read` and `execute` with the tag `unfiltered` | [Log Reader](#log-reader) |
| `security-auditor` | Allow `read` with the tag `access-control` | [Security Auditor](#security-auditor) |

None of them includes another role, so give each together with a role such as `reader` or `operator`.

### Page Editor

The starter role `page-editor` runs **Replace Text** and **Replace Content** of every page: on its tab "Allow", a rule with the types `HomeBlaze.Storage.Files.MarkdownFile`, the paths `**/ReplaceText` and `**/ReplaceContent` and the actions `read` and `execute`. An agent with `["reader", "page-editor"]` reads everything, changes the text and layout blocks of pages, and gets `invoke_operation`, `edit_markdown` and `write_markdown`, but runs no other operation and writes no property. To limit it to some pages, use paths such as `Notes/**/ReplaceText` and `Notes/**/ReplaceContent` instead. Do not allow `execute` on a whole branch, such as `Notes/**`, for this: it runs every operation below that branch, not only the page operations.

### No Page Editing

The starter role `no-page-editing` denies the same two operations: on its tab "Deny", a rule with the types `HomeBlaze.Storage.Files.MarkdownFile`, the paths `**/ReplaceText` and `**/ReplaceContent` and the action `execute`. An agent with `["operator", "no-page-editing"]` operates devices and sends notifications but cannot change pages. Other text that agents and people read stays writable, see [Narrowing Checklist](#narrowing-checklist). It is still offered `edit_markdown` and `write_markdown`, as the tools follow the allow rules of its roles, but every call of them, and of the two operations through `invoke_operation`, is refused. Give it to agents that read untrusted text, such as web content or pages many people edit, and to people whose deny rules must not be bypassed by steering an agent with broader roles through a page, see [Narrowing Checklist](#narrowing-checklist).

### Agent Chat

Nobody but a full administrator chats with an agent or reads its shared history until a role names the [opt-in tag](#opt-in-tags) `agent-chat`. The starter role `agent-chat` has an allow rule with the tag `agent-chat` and the actions `read` and `execute`; give it to the people who may chat, together with their other roles. To limit it to one agent, add the path of the agent to the rule, such as `Agents/House Assistant/**`, or make a copy of the role for that agent.

Chatting acts with the agent's roles, see [Who May Chat With an Agent](#who-may-chat-with-an-agent): do not give this role to people whose roles deny what the agent's roles allow, and narrow the roles of the agent before you give it to more people. Visitors who are not signed in never reach agents, also when `anonymous` holds this role.

### Log Reader

An agent or `/mcp` client that analyzes the system needs `Get Recent Logs` and `Get Recent Events` of the host system, which are [unfiltered queries](#unfiltered-queries). The starter role `log-reader` has an allow rule with the tag `unfiltered` and the actions `read` and `execute`, and nothing else: it includes no role. Give it to the agent with its `Roles` together with the role it already uses, such as `["reader", "log-reader"]`, or add it to the roles of `mcp` with "Set Roles". To make it one role that also reads everything else, add `reader` to its "Includes". To limit it to the logs or the events, add the path `**/GetRecentLogs` or `**/GetRecentEvents` to the rule.

Granting these queries is the decision that the role reads every entry unfiltered: the log entries and events of all subjects, including values that its other rules hide and the user names that the logging of sign-ins records. Values that look like secrets are replaced by `***` in the logs, which is best effort, and members marked secret are left out of events, see [Recent logs](monitoring.md#recent-logs).

### Security Auditor

Nobody but a full administrator reads the roles, their rules and the users until a role names the [opt-in tag](#opt-in-tags) `access-control` (automation conditions aside, see [Automations](#automations)). The starter role `security-auditor` has an allow rule with the tag `access-control` and the action `read`; give it to the people, agents or `/mcp` clients that review who may do what, together with their other roles, such as `reader`. They read every role and its rules, and every user with their roles, the setting "Administrator" and whether it is built in; people also read the account state. The [system rules](#system-rules) keep the private details of users from everyone without the setting, the account state from agents and `/mcp` clients, all of it from visitors, and every operation and the history from everyone without the setting. The rules of a role can name paths of subjects that the other roles of the reader hide, see [Known Limits](#known-limits).

### Household Member

Give the person the built-in role `operator`. They read everything, switch and set values, and run operations, but change no configuration or subjects: the system rules keep [administration](#administration) for full administrators. They can edit page text and layout; add [`no-page-editing`](#no-page-editing) to take that away. For a person who only looks, use `reader`. Add [`agent-chat`](#agent-chat) when they may chat with agents.

### Operator Without Operations

Create a custom role `write-only-operator` that includes `operator` and, on the tab "Deny", has a rule with the tag `operation` and the action `execute`. It writes properties like `operator` but runs no operation, so it changes state values but sends no notification, changes no page and starts nothing. Its agents get `set_property`, and are still offered `invoke_operation`, `edit_markdown` and `write_markdown`, as the tools follow the allow rules of its roles, but every operation they call is refused. The edit form may show the stronger web warning for such an agent for the same reason.

### Guest

Create a custom role that allows what a guest needs and nothing else. For example, `guest` reads one page and its devices and runs the light operations:

1. Do not include `reader`. A role that does not include it needs `read` on the properties that hold subjects along the way, so add an allow rule with the tag `subjects` and the action `read`.
2. Add an allow rule with the paths `Guest/**`, a folder that holds the pages of the guest, and `Devices/LivingRoom/**` and the action `read`.
3. Add an allow rule with the types `HomeBlaze.Abstractions.Devices.Light.ILightbulb`, the paths `**/TurnOn`, `**/TurnOff` and `**/Toggle` and the action `execute`, plus `read` so that the methods are listed.
4. Check the result on the tab "Preview" with a subject of each branch.

A guest then sees only what these rules allow; without a role that names `access-control`, they do not see roles and users, and the [system rules](#system-rules) keep the private details of users from them in any case. Give a guest their own user rather than roles on `anonymous`, so that they run operations that require confirmation through their dialog and nobody else gets their rights. Mind the [known limits](#known-limits): a read deny hides a member path, it does not stop data that flows through a derived property or the source of a page.

### Wall Tablet

A tablet on the wall that shows a dashboard without anyone signing in: give `anonymous` the role `reader`, or a custom role that reads only the dashboard, and use `operator` when the tablet should also switch devices. Everyone who can reach HomeBlaze then gets these rights without signing in. The [system rules](#system-rules) never let visitors run an operation that requires confirmation, such as unlocking a door, also with `operator`, and never let them read roles and users, reach an agent or edit a page. Operations that ask for no confirmation still run, such as the charging and climate commands of vehicles, so add the rule of [Deny the Climate Commands](#deny-the-climate-commands) when the tablet must not run them, or restrict the role to the paths the tablet needs. Do this only on a network that only trusted devices reach, never on one that is reachable from the internet, and not behind a reverse proxy that is open to the internet. The alternative is a user for the tablet, signed in once with "Keep me signed in", which lasts 14 days and renews while it is used or a page stays open; a signed-in person runs operations that require confirmation through their dialog.

### MCP Clients

`/mcp` is closed until a full administrator creates the key of the user `mcp` and gives it to the clients, see [Connecting MCP Clients](#connecting-mcp-clients). The user `mcp` holds `reader` by default, which reads everything but secrets and the members with an [opt-in tag](#opt-in-tags), and runs every query but the [unfiltered queries](#unfiltered-queries). For clients that should not read some data, create a custom role `mcp-reader` that includes `reader` and has deny rules for what the clients must not read, such as [the location of vehicles](#location-of-vehicles), and give it to `mcp` in place of `reader` with "Set Roles". For clients that analyze the system from its logs and events, add the starter role `log-reader`, see [Log Reader](#log-reader). For clients that review the roles and users, add the starter role `security-auditor`, see [Security Auditor](#security-auditor); they never read the private details and the account state of users. Clients never run operations that require confirmation or a user interface, never reach agents and never change roles and users, whatever the roles of `mcp` allow.

### Vehicle Charging

This recipe covers the charging and the climate of a vehicle. An agent that charges an electric vehicle, such as on solar surplus, needs to start and stop charging and set the charge limit; one that prepares it for a trip also needs to start and stop the climate. Neither needs anything else of the vehicle. Create a custom role `vehicle-charging`:

1. On the tab "Roles", include `reader`, or a role that reads only what the agent decides from, such as the vehicles and the meters.
2. On the tab "Allow", add a rule with the types `HomeBlaze.Abstractions.Devices.Vehicles.IVehicleChargingController`, the paths `**/StartCharging`, `**/StopCharging` and `**/SetChargeLimit*` and the actions `execute` and `read`. `**/SetChargeLimit*` also covers `Set Charge Limits` of a Bluelink vehicle.
3. For the climate, add a second rule with the types `HomeBlaze.Abstractions.Devices.Vehicles.IVehicleClimateController`, the paths `**/StartClimate*` and `**/StopClimate` and the actions `execute` and `read`. `**/StartClimate*` also covers `Start Climate With Defrost` of a Bluelink vehicle. Leave this rule out for an agent that only charges.
4. Check the result on the tab "Preview" as "Agent, automation or MCP client" with the `Charge` and `Climate` subjects of a vehicle, such as `/Devices/Bluelink/Vehicles[VIN]/Charge`.

Give the agent `"roles": ["vehicle-charging"]`, which gives it `invoke_operation`. `Refresh` of a Bluelink vehicle and `Wake Up` of a Tesla vehicle ask for confirmation, so the [system rules](#system-rules) refuse them to agents, automations and `/mcp` clients whatever a role allows.

#### Deny the Climate Commands

The charging and climate commands ask for no confirmation, so every agent, automation and `/mcp` client whose roles allow `execute` on them runs them, an agent through `invoke_operation`, which such roles give it. That includes the role `operator`: an agent with it can start the climate of a parked vehicle, which uses its battery. For agents, automations and `/mcp` clients that operate other devices but not the climate of vehicles:

1. Create a custom role `operator-without-climate` that includes `operator` and, on the tab "Deny", has a rule with the types `HomeBlaze.Abstractions.Devices.Vehicles.IVehicleClimateController`, the paths `**/StartClimate*` and `**/StopClimate` and the action `execute`. To deny charging as well, add the types `HomeBlaze.Abstractions.Devices.Vehicles.IVehicleChargingController` and the paths `**/StartCharging`, `**/StopCharging` and `**/SetChargeLimit*` to the rule.
2. Give it to the agents, the automations and `mcp` in place of `operator`, as a deny rule binds only who holds its role.

A person who chats with such an agent cannot have it start the climate, whatever their own roles allow, as chatting acts with the agent's roles, see [Who May Chat With an Agent](#who-may-chat-with-an-agent).

### Location of Vehicles

The `Location` of a vehicle, and the navigation of a Tesla vehicle, tell where its driver is. Hide them from guests and `/mcp` clients with a deny rule on `read` and `history`:

1. Add a rule to the tab "Deny" of the role, such as `guest`, with the types `HomeBlaze.Abstractions.Devices.Vehicles.IVehicle`, the path `**/Location` and the actions `read` and `history`.
2. For a Tesla vehicle, add a second deny rule with the types `Namotion.Devices.Tesla.TeslaNavigation` and the same actions, which hides the destination of the active route.
3. For `/mcp` clients, add these deny rules to the role `mcp-reader` of the [MCP clients](#mcp-clients) recipe.

The VIN of a vehicle, `Vin` and `SerialNumber`, and the email address of an account, `Email` of a Bluelink account and `AuthenticatedUser` of a Tesla account, are plain values, not secrets, so every role that reads them shows them; deny them the same way when they must stay private. The vehicles of an account are keyed by VIN, so their paths, such as `Vehicles[VIN]`, still name it.

---

## Signing In

HomeBlaze shows its pages only to a signed-in person, or to a visitor who is not signed in when the built-in user `anonymous` holds roles, see [Anonymous and MCP](#anonymous-and-mcp). Anybody else gets an empty frame with the product name and the dialog that signs them in, at any address they open: no navigation, page, widget or plugin is rendered, not even in the first response, and they return to the page they opened once signed in. A visitor who is not signed in gets the roles of `anonymous`, which has none by default, so nothing but that dialog is shown until an administrator gives `anonymous` roles; then the app shows and the user menu offers "Sign in". A person who signs in and may see nothing, such as one without roles and without the setting "Administrator", sees "No roles yet. Ask an administrator." instead of an empty application.

Every other address requires a signed-in person as well, or `anonymous` with roles: a request that is not signed in is sent to the start page to sign in, or answered with 401 when it asks for JSON. The exceptions are the sign-in and sign-out endpoints the dialogs use, the keep-alive endpoint that open pages request, `/health`, `/alive`, static files and `/mcp`, which has rules of its own, see [Anonymous and MCP](#anonymous-and-mcp). The password and display-name endpoints require a signed-in person, also when `anonymous` holds roles. Loading the app without being signed in is limited to 60 requests per minute from one client address (an IPv6 client counts per /64 network), which allows about a dozen page loads a minute; a signed-in person is not limited. The limit counts requests, so it relies on WebSockets: with long polling every poll counts, and a client that falls back to it runs into the limit quickly. All visitors who are not signed in and have no client address share one partition.

Users and their roles live in the authentication database, `authentication.db` in the [data folder](configuration.md#data-folder). Set `Authentication:Database` to use another file, see [Configuration](configuration.md#authentication). Passwords are stored as hashes and are never shown.

### First Start

On the first start, with no user other than the built-in ones, HomeBlaze creates the user `admin` with the setting "Administrator", no roles and an empty password:

1. Open HomeBlaze and sign in as `admin` with an empty password.
2. HomeBlaze asks for a new password before anything else, in a dialog that only signing out leaves. A password has at least 10 characters.
3. Add the other people with the operation "Add User" of the `Authorization` subject, see [People and Users](#people-and-users).

The empty password is accepted from any address until a password is set. While `admin` has none, every start logs a warning and full administrators see a banner, because whoever reaches the server first can claim the administrator. Set the password right after the first start, or start HomeBlaze only on a network you trust until you have.

A file `authentication.db.seeded` next to the database file records that this seeding happened. While that marker survives next to the database and the database holds no users, such as after the database was lost or emptied, nothing is seeded: every page shows "Authentication unavailable" with the reason, which points to `--reset-admin`, so that a lost or emptied database never reopens the empty password. The marker belongs to the database file: deleting both, or pointing `Authentication:Database` at a file that does not exist (its marker does not exist either), seeds `admin` with an empty password again, see [Configuration](configuration.md#authentication). See [Recovery](#recovery).

### Signing In and Out

- **Sign in**: the dialog asks for the user name and the password. The user name is lowercased before it is looked up, so `Rico` signs in as `rico`. "Keep me signed in" keeps the session for 14 days, renewed while it is used; otherwise the session ends with the browser. An open page renews its session in the background, so a wall panel stays signed in while it shows a page, also without a reload. Over plain HTTP the dialog warns that the connection is unencrypted, see [Remote Access](#remote-access).
- **Wrong passwords**: an unknown user and a wrong password give the same message. Five wrong passwords lock the user for five minutes. This lockout only stops guessing: it refuses signing in and changing a password, which asks for the current one, but not setting the password a person must change, which does not. A session that is signed in already keeps working, including managing users. At most 10 attempts per minute to sign in or set a password are accepted from one client address (an IPv6 client counts per /64 network); more get "Too many attempts. Try again later." Attempts that arrive without a client address, such as through a proxy that sends no forwarded headers, share one such limit, so one client there can block signing in for all others, see [Remote Access](#remote-access).
- **Must change the password**: a person who signs in with an [initial password](#initial-passwords), or as `admin` with the empty password, sees only the dialog that sets the password, which only signing out leaves. It does not ask for the initial or empty password again. Until then they may see and do nothing, and every other address answers 403, except the keep-alive endpoint, which answers every request alike, and `/mcp`, which checks its key first.
- **Account**: the user menu shows who is signed in, with the display name and the user name below it, "Account" and "Sign out". "Sign out" signs out every tab of that browser: the other open tabs reload and show the sign-in dialog. Signing out takes effect at once and without a question in the tab that signs out and in every other tab that receives the message to reload, and unsaved text in these tabs is lost. The Account dialog says "Signed in as" the display name followed by the user name, lists the roles of the person, sets their [display name](#display-names) and changes their password, asking for the current one; a wrong current password counts like a wrong sign-in.
- **Sessions end** when a person's password is reset or changed, they are locked or removed. Open pages are signed out at once when the change is made through HomeBlaze, as is every other request with the cookie of a session that ended, and an ended session stays ended, also after the person is unlocked or sets a new password. Every open page is checked again every 5 minutes, so a change made another way, such as by restoring the database, takes up to about 5 minutes to reach them. Changing your own password keeps the session of the tab that changed it, but signs out the other tabs of the same browser as well: they show the sign-in dialog until they are reloaded, which picks up the new session. Changing the roles of a person does not end the session: the open pages switch to the new roles at once, so a removed right does not survive in an open tab either.

### Initial Passwords

Adding a user and resetting a password give the user a random initial password, which signs in for 24 hours and is shown once, to the person who did it, in the dialog "Initial password for NAME" with a button that copies it. The password is kept only by that dialog, so note it before you click "Done", and pass it on to the person in a safe way. They sign in with their user name and the initial password in the usual sign-in dialog and then must choose their own password, see "Must change the password" above; the initial password cannot be chosen again. Their own password replaces it, so the initial password no longer signs in.

After 24 hours the initial password is refused. A wrong password gives the usual message, but the right initial password once it expired gives "This initial password has expired. Ask an administrator to reset your password." and does not count as a wrong password. A session that signed in with it before gets the same message when it sets a password. A reset gives a new initial password.

### Recovery

`--reset-admin` creates `admin` when it is missing, gives it the setting "Administrator", removes all its roles, so that no role, such as one with deny rules or one that cannot be used, narrows it, removes its password, an initial password included, so that it signs in with an empty password and must set a new one, unlocks it, ends every session of every user and writes the seed marker. It then exits without starting the server, so it can run while no one can sign in. Stop HomeBlaze first, then run it once:

```bash
dotnet run --project src/HomeBlaze/HomeBlaze -- --reset-admin
```

In Docker, run it as a one-off container on the same data folder:

```bash
docker compose stop homeblaze
docker compose run --rm homeblaze --reset-admin
docker compose up -d
```

The empty password is accepted again until `admin` sets a new one, so sign in at once. There is no setting for this, so it cannot stay switched on by accident.

---

## People and Users

Users are managed with operations in the subject browser. Select the `Authorization` subject: its pane lists the users under "Users" for full administrators, and read-only, within the limits of the [system rules](#system-rules), for people with a role that names the [opt-in tag](#opt-in-tags) `access-control`, and has the operation "Add User". The pane of a user shows their roles, whether they are an administrator ("Administrator"), whether an administrator locked them ("Locked"), until when signing in is blocked after [wrong passwords](#signing-in-and-out) ("Signing in blocked until"; once that time has passed, they can sign in again), whether they still have to set a password, when they last signed in, for `mcp`, whether it has a key, and for `anonymous`, a `Warning` while it has roles, and has the operations below. Each operation runs at once and reports a refusal with its reason.

Only full administrators manage users and the `mcp` key: no role lets anybody else run these operations, as the [system rules](#system-rules) leave the operations of `Authorization` and `User` to administrators, and a person without the setting gets "Only a full administrator can manage users.". A full administrator assigns any role, whichever roles they hold. People change their own password and display name in the Account dialog.

| Operation | What it does |
|-----------|--------------|
| "Add User" of the `Authorization` subject | Adds a user with a name, see [Names](#names), an optional email address and roles, and shows their [initial password](#initial-passwords). A name with uppercase letters is refused, not lowercased; `anonymous` and `mcp` are taken |
| "Set Roles" | Replaces the roles of the user. Open sessions switch to the new roles at once |
| "Set Display Name" | Sets the [display name](#display-names) of the user, or removes it when empty. Their sessions keep going |
| "Set Administrator" | Sets whether the user is an administrator. Only a full administrator may, and not for `anonymous` and `mcp`. Their sessions keep going |
| "Reset Password" | Replaces the password with a new [initial password](#initial-passwords), which it shows, and ends the sessions of the user. Nobody resets their own password, full administrators included: the reset would end the session before the initial password is shown. Change your own password in the Account dialog instead |
| "Lock", "Unlock" | A locked user cannot sign in and their sessions end. "Unlock" also ends a lockout after wrong passwords; when the user was not locked by an administrator, their sessions keep going |
| "Remove" | Removes the user and ends their sessions |
| "Create Key", "Revoke Key" of `mcp` | Create and remove the key of the external MCP endpoint, which is closed without one, see [Anonymous and MCP](#anonymous-and-mcp) |

The field "Roles" of "Add User" and "Set Roles" picks the roles from a list with a chip per selected role. It offers every role to a full administrator and none to anybody else. The roles are checked again when the operation runs, and a refusal reports the reason. "Add User" starts without roles, and "Set Roles" starts with the roles the user holds now, when you may read them. The operations that remove, reset, lock and unlock ask for confirmation first and say what they do.

The pane of a user disables the operations that do not apply to the user, with the reason as tooltip: "Remove", "Reset Password", "Lock", "Unlock", "Set Display Name" and "Set Administrator" on the built-in users, and "Create Key" and "Revoke Key" on every user but `mcp`. Passwords, initial passwords included, and security stamps are never part of a user. Every change of a user, role or the `mcp` key is logged without secrets, as are sign-ins, failed sign-ins and lockouts, which is the record available until an audit trail exists.

One rule protects the installation, counting the unlocked people with the setting "Administrator", whatever their roles, as roles never make an administrator, so no change of roles is refused for it: removing or locking the last unlocked administrator, or taking the setting from them, is refused, also for themselves.

### Names

User names and role names, of the built-in and of custom ones, use lowercase letters `a-z`, digits `0-9`, `.`, `-` and `_`, start with a letter or a digit and have 1 to 64 characters, such as `rico`, `kids-room` or `light.operator`. Another name is refused with "The user name is not valid." or "The role name is not valid." followed by "Use lowercase letters a-z, digits, '.', '-' or '_', starting with a letter or digit, at most 64 characters.". Names compare exactly, so `Reader` is not the role `reader`; an agent or a role that names a name that does not exist reports it as not defined. The built-in roles are `reader` and `operator`, the built-in users `anonymous` and `mcp`, and the seeded administrator is `admin`. Only signing in lowercases the typed user name.

### Display Names

A user can have a display name, the name people read in place of the user name, such as their full name, in any script. It has at most 100 characters, spaces around it are removed, and an empty one means none. It contains no control or invisible character, such as a zero-width space or a character that reverses the direction of the text, no line or paragraph separator, no private use character and no character that Unicode does not assign, else "The display name contains a control, invisible, private use or unassigned character.". It needs at least one visible character, so a name of only spaces, marks such as accents, or characters that render blank, such as the Hangul filler, is refused with "The display name has no visible character.", and at most four marks follow each other, else "The display name stacks more than 4 marks on a character.". The user menu and the Account dialog show it with the user name, and the subject browser titles the user with the display name followed by the user name, such as "Rico Suter (rico)", so that two users with the same display name can be told apart. Without a display name they show the user name.

A person sets their own display name in the Account dialog; this needs no administration and is limited like the password attempts. A full administrator sets it with "Set Display Name", which follows the same rules as the other operations on a user. Built-in users have none. Setting it ends no session, and open pages show the new name at once.

### Built-in Users

`anonymous` and `mcp` are built in. They have no password and no display name, cannot sign in, be removed, locked or reset, so their panes show these operations disabled, and only a full administrator changes them. See [Anonymous and MCP](#anonymous-and-mcp).

---

## One Authorization Subject

Only one `Authorization` subject may exist. The create dialog offers the type only while there is none. Agents, automations and `/mcp` clients cannot create an `Authorization` or a `Role`: they create no subjects or files, as that is administration, and change only Markdown pages, whose write rules refuse every added block except layout blocks. A second one can still appear: a full administrator can add one as a block of a page or as a file, and a copied or restored file can bring one. Then:

- neither is used, and each, with each of its roles, shows the status "Only one Authorization subject is allowed; remove the others. Custom roles are unavailable until then.",
- the built-in roles keep working,
- users cannot be added or changed, as the user operations find no single `Authorization` subject and refuse,
- an agent that names a custom role is denied everything with "Invalid roles: Role 'light-operator' is unavailable: Only one Authorization subject is allowed; ...", until one of them is removed,
- a person who holds a custom role gets nothing either, also with the setting "Administrator", as their roles cannot be used. A full administrator without custom roles removes the extra subject; when there is none, `--reset-admin` gives `admin` the setting and clears its roles, see [Recovery](#recovery).

---

## Agents

Each agent has the setting `Roles`, a list of role names:

```json
{
  "$type": "HomeBlaze.AI.Agents.LlmAgent",
  "name": "Light Assistant",
  "providerPath": "/Services/ClaudeCli",
  "roles": ["light-operator"]
}
```

- **Default**: `["reader"]`, for a new agent and for a file without the setting; `"roles": null` gives no roles. Give an agent `operator` or a custom role to let it act.
- **Tools**: the roles decide everything the tools of the agent do. A turn gets a graph tool only when the roles allow what the tool does somewhere, such as `invoke_operation` only when some operation may run and `set_property` only when something may be written, so an agent with only `reader` gets neither. Each call then asks the roles again for the member it touches. The tools follow the allow rules only, so a deny role narrows what the calls may do, not which tools are offered. [Tools and permissions](ai-agents.md#tools-and-permissions) lists which role allows which tool. Only the web tools `web_search` and `web_fetch`, which touch no member, are switched on per agent in its `AllowedTools`; graph tool names in it, such as from an older file, are ignored.
- **Edit form**: the field "Roles" offers the built-in roles and the custom roles, and each selected role shows as a chip below it. A name that is no role, such as a deleted custom role or the old name of a renamed one, shows as an error chip with the tooltip "Unknown role" that can be removed, and so does a custom role that exists but cannot be used, such as one whose name breaks the rule for [names](#names), with the reason as its tooltip. At least one role is required, as an agent without roles is denied everything. The Tools tab shows the graph tools the selected roles give, read-only, the switches of the web tools, and a warning while a web tool is on.
- **Settings tab**: lists the roles and the graph tools they give, and the reason when the agent is denied everything, to a person who may read the roles, and the web tools to a person who may read them.
- **Who may change it**: creating an agent and changing its settings, including its roles, require a full administrator, and so do creating and changing a provider, see [Administration](#administration).
- **When it applies**: each tool call takes the policy of the agent's roles when it starts and decides the whole call with it, so a change of the agent's roles, or of a role with its operations or in its dialog, applies to the next tool call, also within a running turn and on the agent MCP route of the Claude CLI provider. The tools a turn offers and the "Invalid roles" status are taken when the turn starts.

### Invalid Roles

When the roles cannot be used, the agent shows the status Error with "Invalid roles: " and the reason, such as:

- "No roles are assigned.", for a `Roles` list left empty or set to null in the file,
- "Role 'light-operator' is not defined.", for a name that is no built-in or custom role,
- "A role name is empty.",
- why a custom role does not compile, see [Status and Usage](#status-and-usage),
- "Role '...' is unavailable: ...", for a custom role whose name breaks the rule of [Names](#names), or while [several Authorization subjects](#one-authorization-subject) exist.

Turns still run with `update_memory` and the web tools only, so the agent can tell you what it cannot do. The status is checked again when the agent starts, when its settings are saved, after each turn and when a role or the `Authorization` subject changes, so it follows a saved role without waiting for a turn.

### Who May Chat With an Agent

An agent has one conversation, timeline and memory, shared by everyone who chats with it, and its background runs feed their findings into that conversation. Chatting with an agent is an operation of the agent, which is not listed in the browser, and every member of an agent that is not configuration carries the [opt-in tag](#opt-in-tags) `agent-chat`: its chat, `New Conversation`, `Run Now`, `Last Analysis`, its status and activity values and its metadata. No built-in role covers these members, so nobody but a full administrator chats with an agent or reads its shared history until a role names the tag, see [Agent Chat](#agent-chat). The settings of an agent are configuration, which readers read as any other configuration.

- **The agent page** shows the chat, the timeline, the activity and the memory only to a person who may run the chat operation, `execute` on it, and checks again on every message and every save of the memory. Others see "You can chat with this agent only with a role that names the opt-in tag agent-chat; ask an administrator." in place of the chat, the activity and the memory. Reading `Last Analysis` or its history needs `read` on it, which also needs the tag.
- **Acting as the agent**: a chat turn runs with the agent's roles, whoever sends the message, so a person who chats can have the agent do whatever its roles allow, also what their own roles deny, and sees what its background runs report. Give the tag only to people who may do what the agent may do, or give such an agent narrower roles.
- **Run now** requires a full administrator, as it ignores the limits of the background runs, see [Triggers](ai-agents.md#triggers).
- **Agents, automations, `/mcp` clients and visitors** never reach an agent, whatever their roles say, see [System Rules](#system-rules).
- Each tool call of a turn uses the agent's roles at that call, see [Agents](#agents).

The conversation, the timeline, the memory and the session of the LLM are kept when the roles of the agent change, so what the agent saw and wrote under earlier roles stays shown to everyone who may chat with it, and the agent can repeat it in the chat. Before you narrow the roles of an agent that saw more than the people who chat with it may see, start a new conversation, which discards the session, and remove the memory entries that must not reach them; the timeline keeps the earlier runs and chats.

---

## Automations

An automation names its roles in `Roles`, as an agent does, and has none by default. Its conditions, filters and action arguments read every value, opt-in members included, except what the system rules deny, whatever its roles; what a rule renders is readable to whoever reads the rule. See [Authorization](automation.md#authorization) of the automation guide.

---

## Anonymous and MCP

The two built-in users are principals without a password. Only a full administrator changes their roles, with the operation "Set Roles" of the user.

| User | Is the principal of | Default roles |
|------|---------------------|---------------|
| `anonymous` | Visitors who are not signed in | None |
| `mcp` | The clients of the external `/mcp` endpoint | `reader` |

**`anonymous`** decides what anyone who can reach HomeBlaze sees without signing in. With no roles, signing in is required. Give `anonymous` roles only on a network you trust: they apply to everyone who can reach the server, and its `Warning` says so while it has roles. `anonymous` can never administer. See [the wall tablet recipe](#wall-tablet).

**`mcp`** is the principal of `/mcp`, which is off unless `McpServer:Enabled` is true, see [Configuration](configuration.md#mcpserver), and closed until `mcp` has a key. Its roles decide what clients may read, write and run, with the [system rules](#system-rules) for agents and `/mcp` clients. The default `reader` keeps `/mcp` read-only, and there is no separate read-only switch; give `mcp` `operator` to let clients write, run operations and edit pages. All clients share the roles of `mcp`; a role per client is not available yet.

- **Key**: every client must send the key of `mcp` as a bearer token, `Authorization: Bearer <key>`, also one on the server itself; any other request gets 401, whatever its method, on `/mcp` and on every path below it. A browser session does not replace the key. Until a key exists, `/mcp` is closed: every request gets 401 with a text that says how an administrator creates one. A full administrator creates the key with the operation "Create Key" of the user `mcp`, which shows it once in a dialog. It replaces an earlier key and is stored only as a hash. "Revoke Key" removes it and so closes `/mcp` again. Give the key only to the clients, see [Connecting MCP Clients](#connecting-mcp-clients), and keep it as secret as a password: whoever has it gets the roles of `mcp`. The built-in agents do not use `/mcp`, so they need no key and work while it is closed.
- **Requests with the key**: clients send `POST` to `/mcp` with JSON. Any other method on `/mcp` gets 405 with `Allow: POST`, so a client that opens the optional event stream of MCP with `GET` works without it. Another content type gets 415, and a path below `/mcp` gets 404. A `POST` with the key that also carries the session cookie of a person who must change their password gets 403.
- **Origin**: `/mcp` answers 403 to every request that carries an `Origin` header, with or without the key and including a preflight of a browser, so that no web page in a browser can use it with the roles of `mcp`, also one whose host name points to the server (DNS rebinding) and that therefore sends the origin of the server. MCP clients that do not run in a browser send no `Origin` header and pass, so a client that runs in a browser must connect through a proxy that drops the header.
- **HTTPS redirection**: outside Development, when an HTTPS port is configured, a request over plain HTTP is redirected to HTTPS before any of these answers (401, 403, 404, 405 and 415).
- **Metadata**: as for agents, `SetMetadata` refuses values that are no JSON object, and the metadata of a property or subject that the tools do not list as a missing one. A property that the tools do not list, such as a configuration property without `[State]`, gives "The subject has no property '...'.", and a subject that the tools do not list, such as one of a type that is not browsable, gives "No subject at '...' in this storage."

### Connecting MCP Clients

Create the key first, as above. The examples use the address of a container installation, so replace `<host>` with its host name, and `<key>` with the key. Use HTTPS for anything beyond a trusted network, see [Remote Access](#remote-access), as the key is readable on the network otherwise.

**Claude Code** connects to `/mcp` itself:

```bash
claude mcp add --transport http homeblaze http://<host>:8080/mcp --header "Authorization: Bearer <key>"
```

To share the server of a project in its `.mcp.json` without the key, let the header read the key from an environment variable, which each person sets before starting Claude Code:

```json
{
  "mcpServers": {
    "homeblaze": {
      "type": "http",
      "url": "http://<host>:8080/mcp",
      "headers": { "Authorization": "Bearer ${HOMEBLAZE_MCP_KEY}" }
    }
  }
}
```

**Claude Desktop** connects through `mcp-remote`, which needs Node.js. Add the server to `claude_desktop_config.json` and restart Claude Desktop:

```json
{
  "mcpServers": {
    "homeblaze": {
      "command": "npx",
      "args": ["-y", "mcp-remote", "http://<host>:8080/mcp", "--allow-http", "--header", "Authorization:${HOMEBLAZE_AUTHORIZATION}"],
      "env": { "HOMEBLAZE_AUTHORIZATION": "Bearer <key>" }
    }
  }
}
```

`mcp-remote` replaces `${HOMEBLAZE_AUTHORIZATION}` with the environment variable. The variable holds `Bearer` as well, see [Sending a Bearer Token](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/mcp.md#sending-a-bearer-token). Leave out `--allow-http` with an HTTPS address. Keep the file private, as it contains the key.

---

## Watch Paths

The state a background run receives from the agent's `WatchPaths` is read with the agent's roles and the system rules, as the tools read it, so a value the roles may not read, and the state of agents, stay out of the message. A watch path that the roles hide as a whole appears in the background message with the error of a path that does not exist, which points to a watch path the roles do not cover; below a watched subject, what the roles hide is left out. A change the agent's tools do not show starts no background run either, so the timing of runs does not tell when a hidden value changes. An agent watches with its own roles, not with those of the people who chat with it: it reports into a conversation that every person who may chat with it reads, see [Who May Chat With an Agent](#who-may-chat-with-an-agent), so watch only what these people may see.

---

## Page Expressions

When an agent or an `/mcp` client reads a page through the tools, a page expression renders only a property that is readable for the tools at its path: the property, every property on its path and every subject on the way readable. Anything else renders empty, as a secret does, and `ReadEvaluatedContent` with `includeSourcePaths` leaves out its path. So an expression below a branch the roles hide, such as `{{ /Devices/Cameras/Door/IsOpen }}` for a role that denies `read` on `Devices/Cameras/**`, renders empty although `IsOpen` itself is readable. Unlike the tools, an expression may read a member the tools do not list, such as a derived title, when its roles allow it. A value map that an expression applies with `map:` must be readable as well: one the roles hide gives "Cannot resolve map: name", as a missing one does.

For an agent the policy comes from its roles; for `/mcp` clients it comes from the roles of `mcp`. The check applies to queries, such as `ReadEvaluatedContent`, which evaluate pages: they take the permissions of the reader. An operation takes the permissions of its caller only for what it checks about them, such as whether they may write metadata, or run a page operation and read the page's text; what it changes, and the change handlers, renders and background work it starts, are not restricted by the caller's roles.

In the browser the same rule holds for each viewer: a page expression, and a value widget bound by path, shows its value only when the viewer may read the property and every property its path reads through, such as a reference, a collection or the member that holds a named block, and the viewer may read the subject of the property. So a branch the roles hide shows none of its values, also when a subject in it is readable elsewhere, such as `{{ /Devices/Car/Owner/Name }}` for a role that denies `read` on `Owner` while the person is also listed under `/People`; it renders empty otherwise. There is no general read check in the application; page methods take the reader's permissions, and a missing reader means nothing may be read.

---

## Remote Access

- **HTTPS**: the session cookie is marked secure only when the server sees the request as HTTPS. When the address in the browser is not HTTPS, or the server did not see the request as HTTPS, for example behind a TLS proxy that is not trusted, the sign-in and set-password dialogs warn "This connection is unencrypted HTTP: anyone on the network can read the password and take over the session."; the running application shows no such banner. Use HTTPS or a reverse proxy that terminates TLS for anything but a trusted network.
- **Reverse proxy**: a proxy that terminates TLS must tell HomeBlaze the original scheme, host and client address, or the cookie is not secure, the warning appears wrongly and the sign-in limit and the limit of loading the app count the proxy as one client. HomeBlaze trusts forwarded headers only from the proxies you configure: list their networks in CIDR notation in `Authentication:ForwardedHeadersKnownNetworks`, such as `["172.18.0.0/16"]`, or their addresses in `Authentication:ForwardedHeadersKnownProxies`, see [Configuration](configuration.md#authentication). Without either, no forwarded header is applied, because any client could send one to spoof its address. The proxy must support WebSockets.
- **Base path**: HomeBlaze must be served at the root of its host name, such as `https://homeblaze.example.com/`. It does not work below a path, such as `/homeblaze`.
- **Origin check**: the live connection of the browser is refused when its `Origin` header names another scheme, host or port than the request, so the proxy must pass the original `Host` header and the scheme. A request without an `Origin` header is let through. A request to `/mcp` is refused whenever it carries an `Origin` header, see [Anonymous and MCP](#anonymous-and-mcp).
- **Authenticating proxies**: HomeBlaze has its own sign-in; a proxy that also authenticates adds a second layer but does not replace the roles.

---

## Changes From Earlier Builds

Earlier builds of this authorization model had roles, actions and rules that are removed. Nothing is migrated automatically. The authentication database was created anew, so HomeBlaze cannot open one of an earlier build: stop HomeBlaze, delete `authentication.db` and `authentication.db.seeded` in the [data folder](configuration.md#data-folder), start it, claim `admin` as on the [First Start](#first-start), and create the users and custom roles again as the table below describes. An agent or another file that names `everything` or `agent` is denied everything, as these roles are not defined any more, until the role is removed from it.

| Removed | Use instead |
|---------|-------------|
| The built-in role `everything` | The setting "Administrator" for the people who administer, set with "Set Administrator", see [Administrator](#administrator). Remove `everything` from their roles |
| The built-in role `agent` | `reader`, the default roles of a new agent, or `operator` with [`no-page-editing`](#no-page-editing) for an agent that acts but changes no page |
| `operator` as the default roles of a new agent and of an agent file without `roles` | `reader` is the default now; give an agent `operator` where it should act |
| The action `edit` | `execute` on **Replace Text** and **Replace Content** of pages, which `operator` and [`page-editor`](#page-editor) allow |
| The action `administer` | The setting "Administrator": the [system rules](#system-rules) reserve configuration, the members that hold subjects and the operations tagged `administration` for administrators |
| Delegated user management (`administer` on users, assigning only the roles you hold) | Only full administrators manage users. Others read roles and users with [`security-auditor`](#security-auditor) |
| `write`, `execute` or `history` without `read` | Add `read` on the same members, as every action needs read, see [Five Rules](#five-rules) |
| Graph tool names in the `AllowedTools` of an agent | Nothing: the roles decide the graph tools, and these names are ignored. `AllowedTools` holds only `web_search` and `web_fetch`, see [Agents](#agents) |
| Chatting with an agent by holding every role of the agent | The opt-in tag `agent-chat`, see [Agent Chat](#agent-chat) |
| Allowing an unfiltered query by its path or type | Name the tag `unfiltered` in the rule, see [Log Reader](#log-reader) |

---

## Known Limits

- **Derived properties**: a rule on a derived property applies to that property, even when it is computed from properties the roles do not allow to read. Deny the derived property as well.
- **Denies with paths**: a deny with `paths` decides by where a subject is, which has limits; where the location does not matter, select with `types`, `tags` or a `**/Name` pattern instead.
  - A subject held more than once in one collection or dictionary, such as one light at two keys, is matched only through its first place (#931), so a deny written for the other key does not apply to it. Use a pattern that covers both keys, such as `Devices/Kitchen/Lights/**`.
  - When the paths of a subject cannot all be listed, a deny with paths matches every member one of its patterns could match there, so it may deny more than it names, see [Path Patterns](#path-patterns).
  - If the fallback context of a subject that a property still holds is removed, the registry can miss that parent (#917), and a deny with paths does not apply through it.
  - A deny with paths applies where a subject is now, so moving a subject out of a denied branch would escape it. Agents and `/mcp` clients cannot move one: `set_property` refuses properties that hold subjects, and the Markdown tools only change the text and the layout blocks of existing pages, so they never move or add a block other than a layout block. People cannot move a subject either unless they are full administrators: creating, moving and deleting subjects and files require a full administrator, and the controls of the user interface write values only.
- **Inline page editor**: it and its dialogs need a full administrator, see [Administration](#administration).
- **Raw page source**: `ReadRawContent`, and so `search_markdown` and the Markdown tools, show the non-secret configuration values of the blocks of a page, even of subjects the roles hide. `ReadEvaluatedContent` evaluates only the expressions in the text and shows the blocks as written as well. Hide such pages from the agent with a `deny` of `read` on their paths, see [Narrowing Checklist](#narrowing-checklist).
- **Names taken in a folder**: **Create Markdown File**, also through `invoke_operation`, refuses a name that a child the roles hide already uses, or that a file the storage does not load already uses. It requires administration, so only a full administrator whose roles hide such a child can find out, by trying a name, that something with that name exists in a folder they can read. To keep a name secret from such an administrator, deny `execute` on `CreateMarkdownFile` of that folder in their roles.
- **History of removed properties**: `get_property_history` reads only the history of a path that resolves, so the history of a removed device is not available to agents and `/mcp` clients. The history of a resolved property is read under the path it is recorded with, whichever spelling of the path the client used.
- **Subjects with only secrets**: a subject whose only members other than attributes are secrets has no readable member, so it is hidden from every agent and `/mcp` client, as is a subject the roles deny every member of. A full administrator still writes its secrets when the properties that hold it are readable.
- **Page addresses**: `browse` and `search` give a subject with a page its address as `$url`, which is built with the shallowest path of the subject. When a member or subject on that path is hidden, `$url` is left out, so it names nothing hidden, even when the subject is readable for the tools at another path, such as a subject that is also held below a hidden branch.
- **Watch paths**: see [Watch Paths](#watch-paths).
- **Read denies apply to member paths, not to where data flows**: a query, a derived property or the raw source of a page can show data of a member the viewer may not read. Hide such data with a deny on every path it flows through, not on one. A widget checks every value of a device that it shows: a hidden one is left out or shows as missing, with the icons, colors and texts that follow it. A deny on a member does not hide a derived member computed from it, such as a title that contains an address, so deny that one as well.
- **Plugins**: a plugin widget that assigns a property directly, or shows one without the check, bypasses the checks of the UI, see [Administration](#administration).
- **Gaps in collection indexes**: a hidden item of a collection is left out where the item is listed, such as in the subject browser, the path picker and a table, but the other items keep their indexes. A viewer can therefore tell from a gap, such as `[0]` and `[2]` without `[1]`, that an item is hidden, though not what it is.
- **Empty password of `admin`**: on the first start, and after `--reset-admin`, `admin` signs in with an empty password from any address until a password is set, see [First Start](#first-start). Start HomeBlaze only on a network you trust, or keep it unreachable from other devices, until the password is set, and set it right away.
- **Signing out ends one session**: "Sign out" ends the session of that browser only, in all of its tabs. Other browsers and devices stay signed in, as does a tab of that browser whose page could not run the script that reloads it or never receives the message to reload. A tab whose reload is stopped, such as with the stop button of the browser, can keep its old page with a working connection as the person who signed out, so close the browser after signing out on a shared computer. A copied session cookie stays valid as long as it keeps being used, as every use renews it, until the password is changed or reset or the user is locked or removed; an unused one expires after 14 days. To end every other session of a person at once, change the password, or have an administrator reset or lock the user, which ends all of them.
- **The last full administrator is an account**: the rule that keeps a full administrator, see [People and Users](#people-and-users), counts accounts, not people who can sign in. An unlocked full administrator who never signed in with their initial password, also one whose initial password expired, or a seeded `admin` nobody claimed, counts, so the only full administrator who can sign in can still remove, lock or demote themselves. Recover with `--reset-admin`, see [Recovery](#recovery).
- **Timing of refused sign-ins**: every refused sign-in verifies one password hash, but a wrong password for an existing user also stores the failed attempt, which takes a few milliseconds more than a name that matches no user. Someone who measures many attempts may therefore tell whether a user name exists; the rate limit of 10 attempts per minute makes this slow. Do not treat user names as secret.
- **Host names and DNS rebinding**: the origin check of the live connection compares the `Origin` header with the `Host` header of the request, and the account dialogs are protected by tokens of the host they were loaded from. A web page that makes its host name point to the server (DNS rebinding) sends a matching `Origin` and loads its own tokens, so with `AllowedHosts` set to `*` it can open the app with the roles of `anonymous` from a browser on your network, and while `admin` has the empty password, it can claim `admin`. It never gets the session cookie of a person. Set `AllowedHosts` to the host names under which HomeBlaze is reached whenever other devices can reach the server, see [Configuration](configuration.md#allowedhosts).
- **The tool list of `/mcp`**: every tool appears in the list of `/mcp`, also one whose calls the roles of `mcp` refuse; such a call fails with a message that says why. Tell clients which tools the roles allow.
- **People and agents resolve paths under different rules**: a person reads a member when the roles allow reading it and its subject is readable, that is, some chain of readable parents leads to a root; an agent or `/mcp` client needs every member and subject on the path from the root of the tool readable. The same roles can therefore show a value to a person that an agent with these roles cannot reach at the path it uses. Write roles with rules on the branches, not only on single members, so that both rules agree.
- **Addresses through hidden folders**: a subject that is held in more than one place has one address, through the first place, which navigation, links and the address bar show also to a viewer who may see the subject only through another place. The name of a hidden folder can therefore appear in such an address. For that viewer, a link to such a page leads nowhere and a history button can open no history, because both need every member on the path to be readable. Keep a page in one folder only, or name folders so that their names reveal nothing.
- **Validation of the rule editor**: the editor checks the arguments of an action against the operation or property it targets without regard to the viewer, so its list of errors can name the argument labels or the value type of a target the viewer may not see, while the action itself shows that target as missing. The editor opens only for a full administrator, who can already save rules that call operations.
- **Operations are decided by the operation, not by what they change**: running an operation needs `execute` on it, and a full administrator when it requires administration, also when it writes configuration or other members as part of its work, which the roles may not allow writing directly. Deny `execute` on such operations for roles that must not cause these changes.
- **Rule paths in roles**: a role that reads the access control members, see [Security Auditor](#security-auditor), reads the rules of every role, and their paths and types can name subjects that its other rules hide.
- **Chatting acts as the agent**: see [Who May Chat With an Agent](#who-may-chat-with-an-agent).
- **Logs and events are not filtered**: the entries of `Get Recent Logs` and `Get Recent Events` are not filtered by roles, so only roles that name `unfiltered` get them, and those get every entry, see [Unfiltered Queries](#unfiltered-queries).
- **Deny rules and invalid roles bind administrators as well**: an administrator who hides users and roles from themselves with a deny rule, or holds a role that cannot be used, recovers with `--reset-admin`, see [Recovery](#recovery).
- **Page editing is part of `operator`**: whoever may edit a page can place text that agents with broader roles read and act on, so a role with deny rules whose holders must not steer such agents needs [`no-page-editing`](#no-page-editing) as well, see [Narrowing Checklist](#narrowing-checklist).
- **`no-page-editing` closes pages only**: metadata notes, writable text state and operations that send text stay open to `operator`, so a holder can still place text that agents read there, see [Narrowing Checklist](#narrowing-checklist).
- **The `Authorization` subject over OPC UA**: a started OPC UA server never exposes the members of the access control subjects, but the `Authorization` subject in a storage folder still shows up there as an object without members, named by its key in the folder, such as `Authorization.json`. An OPC UA client therefore sees that it exists, though nothing in it, see [OPC UA](opc-ua.md#opc-ua-server).
- **Unknown type names**: a rule may name a type that is not loaded, such as a type of a plugin that is not installed yet, so the role is saved and the name only shows as a warning; until the type is loaded, the rule matches nothing.

### Follow-ups

These are not available yet and are tracked in #1102:

- **A conversation and memory per person** for agents: today chatting acts as the agent and shows its shared history to everyone who may chat with it.
- **Scoped administration**, such as administering only some subjects or pages, and **administration of everything except users**, which needs a second setting and a last-administrator rule that counts someone who can still manage users.
- **Administrator agents**: an agent never administers today.
- **One key per MCP client**: all clients share the key and the roles of `mcp`.
- **An audit trail** of changes; until then the log records changes of users, roles and the `mcp` key.
- **Agents, automations and MCP clients that act as users**: an agent or automation would name the user it runs as, and each MCP client would authenticate with the key of a real user in place of `mcp`, so that the user decides what they may do and the channel decides how, through the system rules for agent turns, automation runs and MCP calls.

---

## Related Documentation

- [AI Agents](ai-agents.md) - The agents, their tools and the web tools
- [Installation](installation.md) - First start, backups and upgrading
- [Configuration](configuration.md#authentication) - The `Authentication` settings and the external MCP server
- [Security Design](../architecture/design/security.md) - The design of graph authorization
