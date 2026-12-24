---
title: Welcome to HomeBlaze
navTitle: Home
---

# HomeBlaze v2

> A modern home automation platform built on **Namotion.Interceptor** for real-time object tracking and automatic persistence.

HomeBlaze v2 is a complete rewrite that treats your file system as the source of truth. JSON files become live objects, markdown files become documentation, and everything is browsable in a modern UI.

---

## Key Features

| Feature | Description |
|---------|-------------|
| **Live Tracking** | Property changes propagate instantly to the UI |
| **Auto-Persistence** | `[Configuration]` properties save automatically |
| **File Watching** | External file edits show up within seconds |
| **Protocol Exposure** | *Planned:* OPC UA and MQTT integration |
| **Markdown Docs** | Write docs in markdown, view them beautifully |

---

## Architecture Overview

HomeBlaze uses a **digital twin** approach where files become tracked objects:

```
File System                    Object Graph
------------                   ------------
Root.json          -->         FluentStorageContainer
  Files/
    motor.json     -->           Motor (BackgroundService)
    Readme.md      -->           MarkdownFile
    docs/          -->           Folder
      setup.md     -->             MarkdownFile
```

### Core Concepts

1. **Subjects** - Tracked objects with intercepted properties
2. **Storage Containers** - Mount points that materialize files into subjects
3. **Configuration** - Properties marked `[Configuration]` persist to JSON
4. **State** - Runtime properties that don't persist

---

## Quick Start

> **Try the Demo!** The `Demo/` folder includes 5 motors, and a simulated house with PV, a battery, two chargers and an energy manager. Navigate to the **Browser** to see them live, or read the [Demo Setup Guide](Demo/Setup.md).

### Step 1: Configure Storage

`Root.json` at the top of the data folder (`Data/Root.json` when running from source) defines where subjects are stored. The connection string is relative to the data folder:

```json
{
    "$type": "HomeBlaze.Storage.FluentStorageContainer",
    "storageType": "disk",
    "connectionString": "Files"
}
```

### Step 2: Add Subjects

Create JSON files with a `$type` discriminator:

```json
{
    "$type": "HomeBlaze.Samples.Motor",
    "name": "Cooling Fan",
    "targetSpeed": 1500
}
```

### Step 3: Add Documentation

Create markdown files anywhere in the data folder. They'll appear in the navigation automatically!

---

## Supported File Types

| Extension | Subject Type | Description |
|-----------|--------------|-------------|
| `.json` | *Polymorphic* | Deserialized via `$type` property |
| `.md` | `MarkdownFile` | Rendered markdown with frontmatter |
| `.markdown` | `MarkdownFile` | Alternative extension |
| *folder* | `VirtualFolder` | Container for nested subjects |

---

## Property Attributes

Use these attributes to control property behavior:

- **`[Configuration]`** - Persisted to JSON, editable in UI
- **`[State]`** - Displayed in browser, runtime-only
- **`[Derived]`** - Computed property, auto-updates on dependencies

### Example Subject

```csharp
[InterceptorSubject]
public partial class Motor : BackgroundService
{
    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial int TargetSpeed { get; set; }

    [State]
    public partial int CurrentSpeed { get; set; }

    [Derived]
    public int SpeedDelta => TargetSpeed - CurrentSpeed;
}
```

---

## Browser Navigation

The **Object Browser** shows your entire object graph:

- **Miller Columns** - Click to drill down, like macOS Finder
- **Live Updates** - Properties update in real-time
- **Edit Mode** - Click the edit button to modify configuration

### Object Path Notation

Paths use familiar C# syntax:

| Path | Description |
|------|-------------|
| `/` | The root storage container |
| `/motor` | A motor subject (JSON without extension) |
| `/Demo/Conveyor` | Conveyor motor in Demo folder |

---

## Blockquote Examples

> **Note:** Files are watched. Edit a file externally and see the change in the UI within a few seconds.

> **Tip:** Use frontmatter in markdown files to control navigation order:
> ```yaml
> ---
> title: My Page
> navTitle: Short Name
> icon: Article
> order: 1
> ---
> ```

---

## Storage Backends

HomeBlaze supports multiple storage backends via FluentStorage:

| Backend | Status | Change Detection |
|---------|--------|------------------|
| Local Disk | Supported | FileSystemWatcher and a periodic check |
| Azure Blob | Planned | Polling |
| FTP/SFTP | Planned | Polling |
| SMB Share | Planned | FileSystemWatcher |

---

## Demo System

The `Demo/` folder contains two working examples: 5 motors that simulate a small factory, and a simulated house with PV, a battery and two chargers, for which an energy manager shows what charging with solar power would save.

👉 **[View Demo Setup Guide](Demo/Setup.md)** for detailed exploration steps.

## What's Next?

1. 📂 **Explore the Demo** - Check out the [demo folder](Demo/) with the live factory and the simulated house
2. 📖 **Read Documentation** - Browse the [docs folder](Docs/) for in-depth guides
3. 🔧 **Edit a Motor** - Click any motor in the Browser and change its target speed
4. 📝 **External Edits** - Try editing `Demo/CoolingFan.json` externally and watch it update!

---

*Built with Namotion.Interceptor, MudBlazor, and Markdig*
