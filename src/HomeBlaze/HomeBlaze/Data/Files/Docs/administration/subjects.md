---
title: Subjects, Storage & Files
navTitle: Subjects
---

# Subjects, Storage & Files

This guide covers managing subjects (the objects in the HomeBlaze graph) and how they map to files on disk. For the conceptual overview, see [Concepts](../concepts.md). For app-level settings like logging and the MCP server, see [Configuration](configuration.md).

---

## Managing Subjects

Subjects can be managed in two ways, and both produce the same result:

**Via the Blazor UI:**
- **Create subjects**: "Create" in the subject browser opens a dialog that lists the available types by group, with a search box. Picking a type shows its configuration form together with the file name of the new subject, "Back" returns to the list, and "Create" adds the subject
- **Edit subjects**: Select any subject to view and edit its `[Configuration]` properties in the property panel. Changes are saved back to the JSON file automatically
- **Inspect and operate subjects**: The property panel shows the child subjects of a subject, then its live values and operations, under headings where its type defines [categories](../development/building-subjects/properties.md#categories). Values that are not set are listed in a "No value" line. Open panes follow a subject that is replaced, for example when its file is loaded again, and close when it is gone
- **Create and edit files**: New JSON and Markdown files can be created from the UI. Markdown files open in an integrated Monaco editor with live preview
- **Manage folders**: Create, rename, and delete folders in the storage tree. A folder can be deleted only while it is empty, and the Delete button of its pane is disabled until then
- **Delete subjects**: The Delete button of a pane appears only for subjects that something can delete: subjects stored in files, folders of a storage (enabled only while empty), plugins, and custom roles, see [Authorization](authorization.md). The root storage and the other subjects inside a file have none

**Via files directly:**
- Edit JSON and Markdown files in the `Files/` folder of the [data folder](configuration.md#data-folder) with any editor
- Changes are picked up automatically via file system watching, usually within a few seconds
- This is useful for bulk setup, version control, or scripting

Both approaches work on the same underlying files. The UI is a management layer on top of the file-based storage, not a separate system.

---

## Storage and the Root File

`Root.json` at the top of the [data folder](configuration.md#data-folder) defines the storage location. It is `Data/Root.json` when running from source and `/data/Root.json` in the container.

```json
{
    "$type": "HomeBlaze.Storage.FluentStorageContainer",
    "storageType": "disk",
    "connectionString": "Files"
}
```

| Property | Description |
|----------|-------------|
| `storageType` | `disk` for local files, `inmemory` for testing |
| `connectionString` | Folder with your subjects, relative to the data folder |
| `enableFileWatching` | `true` (default) to follow edits of files on disk through file system events, `false` to switch the events off |
| `reconcileIntervalSeconds` | Seconds between the periodic checks of the folder, which catch changes that no event reported. Default 300, 0 switches the periodic check off |

Changing one of these properties connects the storage again, which recreates every subject in it.

For the design rationale (pluggable backends, recovery behavior), see [Storage Design](../architecture/design/storage.md).

---

## File Types

| Extension | Subject Type | Description |
|-----------|--------------|-------------|
| `.json` | Configured type, `UnknownSubject` or `JsonFile` | Subject defined by its `$type` property, or JSON data |
| `.md` | `MarkdownFile` | Interactive page with expressions |
| Other | `GenericFile` | Basic file representation |

An `UnknownSubject` shows the reason with a warning icon, keeps its file unchanged and is replaced by the real subject once the type can be created. See [Unknown Types](../architecture/design/storage.md#unknown-types) for details.

---

## Folder Structure

Folders in your data directory become the object hierarchy:

```
Files/
├── demo/
│   ├── motor1.json      → /demo/motor1
│   └── motor2.json      → /demo/motor2
└── docs/
    └── guide.md         → /docs/guide.md
```

Folders use `[InlinePaths]`, so children are path segments directly (no `Children[...]` brackets). See [Paths](paths.md) for full syntax.

### Metadata Files

A folder can hold a `.metadata.json`, and a subject file `X.json` an `X.metadata.json` beside it, with titles, icons, the order of children, notes, links, tags and other metadata, see [Metadata](metadata.md).

---

## Creating Subjects

### JSON Format

Create subjects by adding JSON files with a `$type` discriminator:

```json
{
    "$type": "HomeBlaze.Samples.Motor",
    "name": "Conveyor Belt",
    "targetSpeed": 600,
    "simulationInterval": "00:00:02"
}
```

The `$type` property specifies the .NET class to instantiate. Properties marked with `[Configuration]` in the class are automatically persisted. See [Building Subjects](../development/building-subjects.md) for authoring the C# side.

### Values That Cannot Be Read

A value of the wrong type, such as `"targetSpeed": "fast"` for a number or a name that an option does not have, is skipped when the file is read: the subject keeps the default of that property, or the value it had when the file is read again, and takes the other properties. The log names the file and each value that was skipped. Saving the subject, for example after a change in the UI, keeps such a value in the file as it was read. It is replaced once you change that same property to another value and save. To set exactly the default, save another value first or correct the file. In the file, give each named value the type of its property, such as a number for `targetSpeed`, or remove it so that the property keeps its default. A file in the storage is read again on its own once it changes, right away with file watching and otherwise at the next periodic check. `Root.json` is read only at the start, so restart HomeBlaze after correcting it.

A value that holds a subject whose type is not loaded, such as a grid with a widget of a plugin, or that cannot be created, for example because its port is in use, is kept in the same way, and applied once the type is loaded. The subject shows the default of that property, such as an empty grid, or the value it had. When you change that same property, saving is refused with "Nothing was saved: 'cells' was changed, but the file has a value for it that needs types which are not available" or "that could not be created", because saving would lose that value. Undo your change of that property, edit the file, make sure that the plugin has loaded, or remove the cause and restart HomeBlaze: the value of the file then replaces your change.

A key at the top level of the file that names no property, such as a misspelled `enabeld`, is ignored.

### Background Services

Subjects that inherit from `BackgroundService` start automatically when loaded. They stop when removed from the graph.

### Example: Adding a Motor

1. Create `Files/demo/my-motor.json`:

```json
{
    "$type": "HomeBlaze.Samples.Motor",
    "name": "My Custom Motor",
    "targetSpeed": 2000,
    "simulationInterval": "00:00:01"
}
```

2. The motor appears in the browser and starts running immediately.

---

## Widgets

Widgets render subjects inline in markdown pages or reference subjects by path.

### Widget Subject

Use the `Widget` subject to embed another subject's widget by path:

```json
{
    "$type": "HomeBlaze.Components.Widget",
    "path": "/Demo/Conveyor"
}
```

The widget looks up the subject at the specified path and renders its registered component.

For putting widgets on markdown pages with blocks, see [Markdown Pages: Blocks](pages.md#blocks).

---

## Demo Configuration

The demo includes pre-configured motors in the `demo/` folder:

| Motor | Target Speed | Interval |
|-------|--------------|----------|
| Conveyor Belt | 600 RPM | 2s |
| Exhaust Fan | 1,500 RPM | 1s |
| Cooling Fan | 1,800 RPM | 1s |
| Water Pump | 2,400 RPM | 1s |
| Compressor | 3,000 RPM | 1s |

---

## Tips & Best Practices

1. **Organize by function**: Group related subjects in folders
2. **Use descriptive names**: `conveyor-motor.json` is clearer than `m1.json`
3. **Keep paths short**: Deep nesting makes paths harder to maintain
4. **Use blocks for page-specific subjects**: A subject that only one page needs is created by a block on that page. Don't pollute the global graph
5. **Leverage live updates**: Properties update automatically, no refresh needed

---

## Related

- [Paths](paths.md): referencing subjects and properties
- [Markdown Pages](pages.md): building interactive pages
- [Automations](automation.md): rules that react to properties and events
- [Building Subjects](../development/building-subjects.md): authoring subject types in C#
- [Storage Design](../architecture/design/storage.md): storage architecture
