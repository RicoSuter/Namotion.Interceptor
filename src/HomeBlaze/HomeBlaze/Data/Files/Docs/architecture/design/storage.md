---
title: Storage
navTitle: Storage
status: Implemented
---

# Storage Design

## Overview

HomeBlaze persists several categories of data through a pluggable storage layer. Live state is NOT persisted: it recovers from the source of truth (devices, peers) on restart. Everything else flows through `IStorageContainer`.

## What Is Stored

| Category | Examples | Format | Persisted? |
|----------|----------|--------|-----------|
| Subject configuration | Subject settings, topology, plugin list | JSON (`[Configuration]` properties) | Yes |
| Knowledge files | Documentation, runbooks, operating procedures | Markdown with YAML frontmatter |  Yes |
| Documents | PDFs, images, data files linked to subjects | Binary blobs | Yes |
| Metadata | Titles, icons and order in navigation, notes, links, tags and comments (see [Metadata](metadata.md)) | JSON (separate from subject config) | Yes |
| Plugin configuration | NuGet feed URLs, package list | JSON | Yes |
| Property values (live state) | Sensor readings, device status | N/A | No: recovers from field devices (satellites), peers via WebSocket Welcome snapshot (central/standby) |
| Time-series history | Property change history | Via history sink (see [History](history.md)) | Yes (separate concern) |

### Recovery on Restart

Each layer recovers from its source of truth:

| Instance | Recovers from | Mechanism |
|----------|--------------|-----------|
| Satellite | Field devices | Connectors reconnect, read current values |
| Central UNS | Satellites | Satellites reconnect, send Welcome snapshot with full state. Disconnected satellites are not visible. Central only shows live-connected data |
| Standby | Primary | Reconnects, receives Welcome snapshot |

## Storage Abstraction [Implemented]

All persistent files flow through `IStorageContainer` (`HomeBlaze.Storage.Abstractions`), which provides blob-level operations:

| Operation | Description |
|-----------|-------------|
| `ReadBlobAsync` | Stream-based blob reading |
| `WriteBlobAsync` | Stream-based blob writing |
| `DeleteBlobAsync` | Deletes the file of a subject. A path without a subject is left alone |
| `GetBlobMetadataAsync` | Query size and modification time |
| `AddSubjectAsync` | Serialize and persist a subject |
| `DeleteSubjectAsync` | Remove a subject |
| `ChildNames` | Snapshot of the names under which the direct children are stored: a JSON subject without its extension, any other file with it, a folder by its name |

### Backends

The default implementation (`FluentStorageContainer`) uses the FluentStorage library, making the backend pluggable:

| Backend | Use Case |
|---------|----------|
| Local filesystem | Single-instance, development, small deployments |
| In-memory | Testing |
| Azure Blob Storage | Cloud deployments, shared storage for HA pairs |
| Amazon S3 | Cloud deployments, shared storage for HA pairs |
| Other FluentStorage providers | Any backend supported by the FluentStorage ecosystem |

The backend is selected via configuration (`StorageType` + `ConnectionString`), not code changes.

### Planned Backend Strategies [Planned]

Beyond the FluentStorage blob providers, two additional backend strategies are worth investigating for production HA and operational workflows:

**PostgreSQL (primary/standby replication):** Store configuration and knowledge files as rows in PostgreSQL, using streaming replication for HA pairs. The primary node writes, standbys read from read replicas. PostgreSQL handles durability, replication lag visibility, and point-in-time recovery. This is the most robust option for deployments that already run PostgreSQL and need strong consistency guarantees for configuration. Requires a custom `IStorageContainer` implementation (not FluentStorage).

**GitOps:** Store configuration and knowledge files in a Git repository. Changes are committed automatically, providing full version history, diff-based auditing, and rollback to any previous state. Enables infrastructure-as-code workflows where configuration changes go through pull requests before being applied. Well-suited for deployments with existing Git infrastructure and teams that prefer declarative, reviewable configuration management. Could be implemented as a backend that commits on write and pulls on startup.

### Following Changes in the Storage

The subject tree follows the storage through reconcile passes. A pass lists the storage once, compares the listing with the index of what earlier passes loaded, and applies the difference. The startup scan is simply the first pass.

**When a pass runs**

- After a file system event, once the storage has been quiet for 1 second, and after 5 seconds at the latest. The event only names the path. What happened to it is decided by the listing. This needs a storage on disk and `enableFileWatching` switched on.
- After an operation of the application that leaves something for a pass, with the same quiet period and on every storage, see "One thing at a time".
- After the file watcher reported an error: at once, or after the quiet period when a file system event arrives before that pass has started. The pass compares the content of every file, because events may be missing. After a buffer overflow the watcher starts over at once. After any other error it is stopped and started again when the next pass begins.
- Every `reconcileIntervalSeconds`, which covers changes that no event reported. It also runs when file watching is off.
- 5 seconds after a pass that failed, or sooner when an event arrives. That happens at most three times in a row. After that the next event or the periodic pass tries again. The first pass is retried the same way, also when the caller of the connect cancelled it.
- At once when the storage answers again after it refused a call of a pass, which is when the last call that was given up has returned. The refused pass did not reach the storage, so it is not one of the three retries, and no timer retries it. An answer that no refused pass waits for starts nothing. A pass whose own call hit the limit is retried like any other pass that failed, so a storage whose calls always outlast the limit gets that pass and its three retries and then waits for the next event or the periodic pass.
- At once after `TypesChanged` reported added types, for example because a [plugin provider](plugins.md#plugin-providers) loaded a plugin. That pass also loads what the types make a difference for, see [Unknown Types](#unknown-types).
- An event or a request that arrives while a pass runs leads to one more pass after it, never to a second pass next to it.

| Setting | Default | Meaning |
|---|---|---|
| `enableFileWatching` | `true` | Whether file system events lead to passes. Only a storage on disk has events. |
| `reconcileIntervalSeconds` | `300` | Seconds between the periodic passes. Zero or a negative value switches them off, and a value longer than a timer accepts (about 49 days) is shortened to that. |

**What a pass does with a path**

| In the storage | In the index | Action |
|---|---|---|
| present | no | The file is loaded and its subject added. A folder becomes a `VirtualFolder`. |
| gone, or a file that became a folder or the reverse | yes | The subject or folder is removed. |
| size or modification time differs, or an event named it | yes | The content is hashed and the subject reloaded only if the hash differs. The size and time that a file subject shows follow the listing either way. |
| same size and time, not named | yes | Nothing. The file is not opened. |

After a lost event every file counts as named, so the content of every file is compared once. A pass that failed or was cancelled hands the paths it was asked to compare to the pass after it. More than 1,000 such paths are handed on as every file.

- **Exact names.** Paths are compared exactly as the storage reports them, on every platform. A rename is the old path gone and the new one present, which includes a rename that only changes the casing.
- **Moved JSON subjects keep their instance.** A configurable JSON subject that is in the tree keeps its instance when its file moves to another folder or its folder is renamed: in the same pass, exactly one JSON subject with that content disappears and a new `.json` file with the same content appears in another folder. The subject is neither stopped nor recreated. A rename within the same folder creates a new instance.
- **Ignored paths.** A path with a segment that starts with a dot (`.DS_Store`, `.idea`, `._*`) or has a temp name (`~` prefix or suffix, `.tmp` suffix, `.tmp.` in the name) never becomes a subject. That includes everything below a folder with such a name. A visible folder that holds only ignored files shows as an empty `VirtualFolder`.
- **JSON files.** What a `.json` file is follows its content. A file that was first read as plain or invalid JSON becomes its subject once its content describes one, a subject whose file names another type is replaced by a subject of that type, and a subject whose file loses its type becomes a plain JSON file. A `$type` that cannot be created gives an `UnknownSubject`, see [Unknown Types](#unknown-types). A subject that keeps its type is updated in place, and a configuration key that its file no longer has gets the value of a new subject of that type, as after a restart. Content that is not valid JSON, such as a file that is still being written, leaves a subject as it is.
- **Plain files.** A generic file and a plain JSON file hold only size and time, which come from the listing without a call per file. A generic file is never opened.
- **Subjects that are not placed.** A subject that the storage created and that does not reach the tree is taken out of the context again, which stops it when it is a hosted service: a subject whose key is taken, a subject whose file is gone or became something else before a pass placed it, and the subjects of a pass that ended early when its connection ends or the storage is stopped before a later pass placed them. The same holds for the subjects embedded in a markdown page that does not reach the tree.
- **Keys.** A subject that is in the tree keeps its key. A file whose key is taken (the subject file `Docs.json` next to a `Docs` folder) is left out with a warning and loaded again in the first pass in which the key is free. The same holds for a folder. Its files are loaded in the pass that places it or in the one after it.
- **Failed loads.** A file that cannot be loaded is retried when it changes or when an event names it. After an IO error, such as a file that its writer still holds, the next pass tries again. A subject that is in the tree and fails half way through a reload can hold part of the rejected content, and is loaded again when its file changes, which includes a file that is put back to what it was.
- **Folders.** The children of a folder are assigned once per pass, and only when they changed. When a subject moved, everything that is added is assigned before anything is removed, so the moved subject is not stopped and restarted. That also holds for a subject that moves into a folder which takes over the key of another subject that moved away.

**One thing at a time**

Passes and the operations that change the storage (create, delete, write, save configuration) run one after another on a single worker. Only the worker changes the tree, so there is no lock. An operation that arrives during a pass waits for it. Reading a file or its metadata does not go through the worker.

After a write, the worker records the new size, time and hash, so the event that the write raises reloads nothing. Where an operation leaves something for a pass, it asks for that pass itself by naming the path as a file system event would, so the pass runs after the quiet period whether or not a file watcher runs: a blob that is written to a path without a subject, a subject that could not be refreshed after its file was written, a write or a delete that failed or hit the limit after it may have reached the storage, and a delete or a write that replaces a subject, because either can free a key that another file or folder waits for. With a file watcher the event names the same path, and both lead to one pass when they arrive before it starts. Otherwise a second pass follows that loads nothing. A path that never becomes a subject asks for none, and neither does an operation on a storage that was stopped. When size and time cannot be read after the write, the write still succeeds, and the next pass finds the file unchanged by its hash. `WriteBlobAsync` first copies the content it is given, writes from that copy and then refreshes the subject of the file. If refreshing the subject after the write fails, the write still succeeds for the caller, the failure is logged, and the next pass reloads the file, with or without an event.

Code that runs on the worker must not call an operation of its own storage that goes through the worker (create, delete, write, save configuration). Such code is the load of a file subject (`OnFileChangedAsync`) and the `ApplyConfigurationAsync` of a subject whose changed file a pass or a write applies. The call would wait for the work that waits for it, so it is refused. A refused call does not throw where it is made: it returns a task that has failed with an `InvalidOperationException`, and nothing is written. A load that awaits the call fails like any other failed load, and the pass goes on with the other files. Code that does not await the call does not learn that its write did not happen. Reading a file or its metadata is allowed, and so is every operation of another storage.

The same holds for a task or a timer that such code starts and does not await, for as long as the pass or operation that started it runs: its calls are refused until then and queued afterwards.

A subject that has to change its storage from such code makes the call in a task that is started inside `ExecutionContext.SuppressFlow()`, and does not wait for that task:

```csharp
using (ExecutionContext.SuppressFlow()) { _ = Task.Run(() => Storage.WriteBlobAsync(path, content, CancellationToken.None)); }
```

Only work that is started inside the scope, such as that task or a timer, runs without the execution flow. A call that is made directly inside the scope still runs with the flow of the pass and is refused. The call of the task is queued like any other and runs once the pass or operation has finished. Waiting for it there would stall the worker for good, because the call can only run after the code that waits for it has returned.

Nobody observes that task unless the code does. A call in it that is refused or fails, for example because the storage hit the time limit, is not connected or has lost its directory, is lost without a trace unless the task catches the failure and logs it. What the task writes must stay readable until the task runs, which is after the pass or operation has finished: a stream that the calling code disposes when it returns is closed by then.

The storage suppresses the flow itself wherever it creates a subject or assigns to the tree. A task or a timer that a subject starts when it is created or attached is therefore not part of the pass. A call that a constructor, a property setter or a lifecycle handler makes directly still is, and is refused.

**An unresponsive storage**

Every call on the storage client is started on the thread pool and limited to 30 seconds. When such a call hits the limit, a pass ends without changing the tree and sets the status of the storage to `Error`, and an operation fails with a `TimeoutException`. A pass that fails for another reason, such as a listing that meets a file that has just been deleted, ends the same way. No file is marked as failed because of it: the next pass does the work again and compares what the failed pass was asked to compare. While a call that hit the limit has not returned, further calls fail at once instead of waiting again, and a pass that fails this way is not retried on a timer. Once the call has returned, the pass that was refused runs at once. This is about the storage's own client: a storage that is a file of another storage and does not answer fails only its own file in the pass of that other storage.

The storage limits its own reading of the content of a file in the same way: hashing a file, reading a JSON file, and the load of a markdown page. There the limit is a failure of that one file: the pass goes on with the other files, the status stays `Connected`, and the file is loaded when it changes or an event names it. A new file is left out until then, and a file that is in the tree keeps the content it has. A file type from outside this library that reads the stream of its file in `OnFileChangedAsync` has no such limit.

**Connecting and stopping**

Connecting creates the timers, starts the file watcher and then runs the first pass. A file watcher that cannot start, for example because the system has no watches left, is logged as a warning, once until it has run again, and does not keep the storage from loading: the storage is followed by the other passes, and every pass tries to start the watcher again. The pass that starts it compares the content of every file.

The directory of a storage on disk is examined before every call on the storage client that names a path: a listing, a read, a write, a delete. A directory that is missing or cannot be reached fails the call. A pass then fails, at its listing or at the file it was about to load when the directory went away, so the tree stays as it is and the status shows `Error` until the directory is back. Nothing is recorded against a file because of it, and the pass is retried like any other pass that failed. A read or an operation in that state (create, delete, write, save configuration) fails with the same error and writes nothing. Without the check the disk client would create the directory again for a write of a path, or a read or a delete of a path in a folder, and the next pass would find a directory that is there and nearly empty. At connect a missing directory fails the connect, and the passes after it load the storage once the directory exists. A directory that exists and is empty passes this check, also when it is the mount point of a volume that is gone.

A connection to the storage owns its worker, its index and its timers. Connecting again ends the old connection, waits until the work it is running has ended, and starts a new connection with every subject rebuilt. Until the new connection is there, reads and operations fail with "Storage not connected". Applying the configuration of the storage therefore connects again only when a setting of the connection changed (storage type, connection string, container name, file watching, reconcile interval) or the status is not `Connected`. That includes `Error` after a pass that failed, so applying the configuration of the storage in that state rebuilds every subject. A connect that arrives while another one is running waits for it to finish, and applying unchanged configuration after such a wait does not connect again.

`StopAsync` stops the file watcher and the timers, so the tree no longer follows the storage, while writes still work. A pass that is running or already queued on the worker still completes. Behind those passes the worker releases the subjects that a pass created and did not place, because no pass places them any more. An operation after the stop does not place them either: their files count as not loaded, and are loaded anew when the storage follows again. The stop does not wait for the release. `StartAsync` connects again. A connect that its caller cancels, which a stop during the first pass does, leaves the status at `Disconnected` and not at `Error`. Unless the storage was stopped, the connection goes on following its storage and the cancelled first pass is retried like one that failed, whether it was cancelled while it ran or before it started, so the pass that finishes sets the status. `Dispose` ends the connection for good: a connect afterwards fails.

An operation that still waits on the worker when its connection ends fails with "Storage not connected", like an operation that arrives afterwards. Saving configuration returns `false` in both cases.

#### Known Limitations and Follow-ups

- **Network shares.** Nothing has been tested on an SMB share or another network file system. The tests run on a local disk.
- **File watcher errors on Linux.** How the storage handles an error of the file watcher is tested with simulated errors only. It has not been verified against the errors that a watcher raises on Linux.
- **Coarse timestamps.** On a file system with timestamps of one or two seconds, an edit that keeps the size and falls into the same tick is only seen when its event arrives. The periodic pass alone misses it.
- **A long pass delays the UI.** An operation waits for the running pass, which matters at startup, when the first pass loads every file.
- **Subject code on the worker.** A subject whose `ApplyConfigurationAsync` hangs blocks the worker. The 30 second limit covers storage calls, not subject code. That includes a file type from outside this library that reads the stream of its file itself: a read that stalls there holds the worker.
- **Renamed subjects are recreated.** A JSON subject that is renamed within its folder gets a new instance, and so does a renamed markdown or other file. Keeping the instance needs a fix in the core library for entries that are re-keyed inside one dictionary.
- **Blocked keys.** A JSON subject whose key is taken is created and released again each time the blocked file changes or an event names it. A subject enters the context when it is created, so a device can be started and stopped once per such change without ever being in the tree. The same holds for the subjects embedded in a markdown page whose key is taken.
- **Embedded subjects of a page that is not in the tree.** A subject whose block is removed from a markdown page before that page has reached the tree is not released. It stays in the context, and when it is a hosted service it stays started. The same holds for the subjects that a load created when the page was parsed and the assignment of its children then fails. What a parse created for a block that ends as an error, or before it failed or was cancelled, is released by the parser, see Markdown Pages below.
- **Streams outside the worker.** The 30 second limit does not cover a stream that other code reads after `ReadBlobAsync`, for example a download in the UI.
- **Writes that hit the limit.** Such a write keeps running in the background. When it lands, the next pass sees a file that changed and applies it to the subject, also over what was changed in memory since.
- **Writes are not atomic.** A write goes through the storage client directly to the file, not to a temporary file that is then renamed. A write that is interrupted can leave a truncated file.
- **Writes in memory.** `WriteBlobAsync` holds the content in memory while it writes.
- **Empty mount point.** A volume that is unmounted cleanly leaves an empty directory behind, which cannot be told from a storage whose files were all deleted. The pass then removes every subject.
- **Folders on disk.** The disk client creates the folder of a path it writes, reads or deletes. A folder that is deleted while one of its files is being loaded can come back empty.
- **Backslashes in names.** A backslash in a path is treated as a path separator, also on a platform where a file name can contain one. For a file named `a\b.md` the tree shows a folder `a`, and the disk client creates a folder `a` on disk.
- **Reconnect.** A reconnect waits for a connect that is still running, including its first pass, and cannot end it early.
- **No periodic pass.** With `reconcileIntervalSeconds` at zero, a pass that still fails after its three retries is tried again only when the next event arrives, or when the storage answers again after it refused a pass.
- **File watcher that cannot start.** While the file watcher cannot start, only the periodic pass sees changes that are made outside the application, and nothing does when that is switched off.
- **File watcher that stalls while it starts.** A connect waits for the start of its file watcher. While that start stalls, the first pass and the operations behind it wait as well. A stop or a dispose does not wait.
- **Unreadable folders.** The listing comes from the storage client as a whole. One folder that the process cannot enter fails it and with it every pass, also when the folder is hidden or temporary.
- **Files that vanish during a listing.** A file that is deleted while the storage is listed can fail that pass, which is then retried.
- **Cancelled calls.** A call that was given up because its caller was cancelled also makes the client refuse calls until it returns, so a pass in that moment fails and the status shows `Error` until the call has returned and the pass that then runs has finished.
- **Cancelled operations.** A queued operation whose caller cancels is only dropped when the worker reaches it.
- **A save that wrote nothing.** A writer returns `false` for a subject it does not hold and for a storage that is not connected, and the edit panel shows "Configuration saved." all the same. A save that arrives while its storage connects again is therefore reported as saved although nothing was written.
- **Deleting a subject whose file became a folder.** Deleting a subject deletes the file at its path. When that file was replaced by a folder of the same name and no pass has seen it yet, the delete removes nothing from the storage but still succeeds: the subject and its metadata file are removed, and the next pass adds the folder.
- **Saves over outside edits.** Saving a subject writes its file as the subject holds it. An edit that was made to the file outside the application and that no pass has applied yet is overwritten.
- **Foreign write right after an own write.** After a write, the worker records the hash of what it wrote and then reads the size and time of the file. A write by someone else that lands in between is recorded as the own content, so no pass loads it until the file changes again or an event names it.
- **Links to folders.** A symbolic link to a folder is followed, so the files behind it are loaded as files of the storage. A link to a folder that contains the link is followed many levels deep, which loads the same file many times (16 times in a test on macOS).
- **Moved subjects and a pass that ends early.** A moved JSON subject keeps its instance only when the pass that sees the move also reads the new file. When that pass ends early at that read, for example because the storage does not answer, the next pass creates a new instance and the old one leaves the tree. A create or a delete that runs between the two passes takes the old one out of the tree already.
- **A subject that moves into the folder that takes over its key.** When `Docs.json` is moved into a folder `Docs`, which could not be in the tree while the subject held its key, the folder takes that key. The subject keeps its instance, but it is stopped and started once, because its old place and the folder that holds its new place are the same key of the same folder. The same happens to a subject whose folder is renamed or goes away while another moved subject takes over the old name of that folder in the same pass.
- **A stopped storage that connects again.** A storage that was stopped and connects again, by `ConnectAsync` or by applying changed configuration, does not follow its storage. When its first pass ends early, nothing retries it, and the subjects that the pass created stay in the context, and a hosted service among them stays started, until the storage is stopped again, connects again or is disposed.
- **An operation on a stopped storage after a pass that ended early.** A stop forgets what an unfinished pass had created and not placed, also where that pass had replaced the subject of a file. An operation on the stopped storage then takes the old subject of such a file out of the tree, although the file exists. It is loaded again when the storage is started.
- **File watcher after the directory was gone.** Not verified on Linux: after the storage directory was removed and created again, the file watcher may watch nothing without reporting an error, and the storage is then followed by the periodic pass alone. On macOS the events of the new directory arrive.

### File Hierarchy

Files are organized into a `VirtualFolder` tree. Each folder delegates storage operations to its parent `IStorageContainer`. After a pass that completed, a subject is in the index under its path if and only if it is placed in the tree. After a pass that ended early the two differ until the next pass completes: a subject whose file is gone is still shown, and deleting it fails with "Subject not found in storage registry". `AddSubjectAsync` writes the file and places the subject as one step on the worker, and throws without writing when the path is ignored, a file already exists there, or the key is taken.

### File Types

File subjects are created based on file extension via `FileExtensionAttribute`:

| Type | Extension | Description |
|------|-----------|-------------|
| `MarkdownFile` | `.md` | Markdown with YAML frontmatter, widget blocks (`:: Full.Type.Name`) and live expressions (`{{ path }}`) |
| `JsonFile` | `.json` | JSON data without `$type`, including invalid JSON without a `"$type"` marker |
| `UnknownSubject` | `.json` | Placeholder for a file whose `$type` cannot be created, or invalid JSON that contains `"$type"` (see [Unknown Types](#unknown-types)) |
| `GenericFile` | Other | Fallback for unknown extensions, metadata only |

**Metadata files** (`.metadata.json` in a folder, `X.metadata.json` beside `X.json`) never become subjects. How the storage indexes, applies and writes them is in [Metadata](metadata.md).

Plugin authors can register additional file types via `[FileExtension]`. The storage sets `FileSize` and `LastModified` of such a file subject from its listing and calls its `OnFileChangedAsync` when the file is new or its content hash differs. That call runs on the worker of the storage, see "One thing at a time" for what it must not do. A read of the stream of the file in that call is not limited by the storage.

### Markdown Pages [Implemented]

A `MarkdownFile` turns the blocks in its text into child subjects when the file is loaded and again each time it changes. [Markdown Pages](../../administration/pages.md) describes the syntax. The code is in `HomeBlaze.Storage`, and the rendering is in `HomeBlaze.Storage.Components`.

| Unit | Location | Responsibility |
|------|----------|----------------|
| `MarkdownPageParser` | `HomeBlaze.Storage/Pages` | Page text to a tree of blocks with their positions in the source. Owns the grammar of the head line (`MarkdownBlockHead`) and reports the errors that are visible from the syntax alone. Knows nothing about subjects. The parsed `MarkdownPage` tells the editor where a new block goes and how many colons it gets. For that alone it reads the slots of the types around the place, which the editor finds by their names |
| `MarkdownBlockContainerParser` | `HomeBlaze.Storage/Pages` | The Markdig block parser for the colon lines, which replaces Markdig's custom containers in the pipeline. A colon line starts with a run of two or more colons, and `MarkdownBlockFence` is the one place that names the character. A colon line is a head line only when the text after the colons starts with a letter, `_` or `{`. With any other text the line is no colon line and stays markdown text. A head line ends every open block with as many colons or more, together with the blocks that are still open inside them, and opens its block in the container that remains, so the open blocks always have more colons the further in they are. A colon line with nothing after the colons is a closing line. It closes the innermost open block with the same number of colons, together with the blocks that are still open inside it. The end of the page ends every open block, and a block without a closing line is no error. A colon line ends a block only when nothing but blocks is open between the line and that block: inside a quote or a list item it reaches no block around them, where a head line is reported as a block at a place that allows none and a closing line as a line that closes nothing. A block is never ended when Markdig asks it to continue, so the blocks inside it see the line first and a code block keeps a colon line as text. A raw HTML block would keep a colon line as well. It is ended for a closing line that has the number of colons of a block around it, and for a head line when the HTML block is of a kind that an empty line ends. Only blocks may be between the HTML and that block. A script, a style element, a comment and the other kinds that end at an end of their own keep a head line, and a closing line of another length stays part of the HTML. After a definition list, Markdig takes the first colon off a line before the parser sees it, so a colon line there is read with its first colon restored. A closing line that closes nothing becomes a node of its own, which the page parser reports as an invalid block of one line. The node of a block records whether a closing line of its own ended it and its last line, which without a closing line is its last line of content. The span of the node ends exactly only with a closing line |
| `MarkdownSegmentBuilder` | `HomeBlaze.Storage/Pages` | Renders the parsed page to HTML once and cuts the HTML into segments that follow the nesting of the blocks: HTML, expressions and blocks with their content. Writes the error boxes for syntax errors and for the old `subject(name)` form, a fenced code block with that language. Writes the braces inside markdown code as character references, so an expression in code is shown as written. `FindExpressions` gives the editor and the "Read Evaluated Content" query the expressions in the page text by the same rule: an expression between two pairs of braces without a brace in it, and no brace inside markdown code counts. In running text a Markdig inline parser reads the expression before emphasis and tables, so its `|`, `<` and `==` need no escaping. In HTML that the page writes, an expression is found in the rendered HTML, where `<` is written `&lt;`. It reads the text and not the rendered page, so it also finds an expression that the page does not render: one in the front matter, in the content of an invalid block or on the head line of a block, and one whose braces enclose markdown markup or the border of a block |
| `MarkdownContentParser` | `HomeBlaze.Storage/Internal` | Segments to the content of the page and its subjects. Creates the subject of a block or updates the existing one in place, fills its slots, and reports the errors that need the types |
| `SlotMap` | `HomeBlaze.Storage/Pages` | Reads the `[Slot]` declarations of a type for the content parser and reports a declaration that cannot be used |
| `MarkdownFragment` | `HomeBlaze.Storage/Pages` | The subject that holds the content of one slot. Its `Children` have the same type as the `Children` of the page |
| `MarkdownBlockWriter` | `HomeBlaze.Storage/Pages` | Writes the configuration of one block back into the page text. Replaces the head line and the `json` block and never touches the content of the block. A block without a closing line gets none. Also creates the text of a new block for the editor, which always has a closing line. What it adds gets the line ending of the page |
| `MarkdownContentView` | `HomeBlaze.Storage.Components/Files` | Renders the children of a page or of a fragment. Each top-level block without an expression is a markup string, and each widget is rendered through `SubjectComponent`. A block with expressions is a list of frames, which `MarkupTemplateRenderer` renders element by element, so a value change changes only the text or the attribute that shows it. A block that `MarkupTemplateReader` cannot read is one markup string with its values, which a value change replaces (see [Updates in Place](#updates-in-place)). So is every block in the page editor, where a block of text is a widget. An HTML block stays joined with the block before it, and from the first top-level block whose raw HTML opens an element on, the rest of the page is only split at widgets. `MarkdownMarkup` in `HomeBlaze.Storage/Internal` does the joining, once per loaded page for all its views and once per view in the page editor: its segments hold the expressions and no values, which every render reads again, each path once (`MarkdownPathValues`) |
| `MarkupTemplateReader` | `HomeBlaze.Storage/Internal/Templates` | Reads the markup of a block with expressions into frames. It accepts only markup that a browser builds exactly as written, because elements that are added one by one are not corrected by the HTML parser of the browser. `MarkupElementRules` lists the elements it knows, where they can stand and which can hold a value. Unknown elements are always refused, so one that is missing there costs an update in place and not the look of the page |
| `MarkdownDecorationParser`, `BlockOutlineDecorations`, `MarkdownBlockMatcher`, `MarkdownBlockNames` | `HomeBlaze.Storage.Components/Models` | The regions that the editor marks and the outline of every block, which colors its fences by depth, labels its closing line and makes it foldable, the check that a block of the editor text is the same block as in the saved page, and the check of the name that the editor gives a new block |

The subjects of a page with a card and a named motor:

```
Page.md                     MarkdownFile
  Children
    Card_0                  Card
      Content               MarkdownFragment
        Children
      Footer                MarkdownFragment
    mymotor                 Motor
```

- **Text.** The text and the expressions of a page are not in the graph, because a subject there costs several times the memory of its text. The `Children` of a page and of a fragment are a `MarkdownContent`: its entries are the block subjects, and its `Items` also have each `HtmlSegment` and `RenderExpression`, in page order. It is replaced as a whole, also when only text changed, which is how a view learns of new text. A reload keeps an item that is the same at the same place, so a selected text stays selected. An `HtmlSegment` is a subject only because the page editor selects subjects.
- **Keys.** The key of a block subject is its `#name`, or its type name and its position among the blocks of its content when it has no name, so that text and expressions around it do not change it. A reload finds an existing subject by its key in the same `Children` dictionary. Values of a typed list slot are matched by their name, and without a name by their position. A read of exactly the text that the page last described, such as the read inside the write of an edit in Inline mode, takes the subjects of that description by block instead. The edit has carried them to their new blocks, so a moved, inserted or deleted block leaves every other subject in place.
- **Snapshot.** `MarkdownFile` keeps the result of a parse as one immutable `MarkdownParseResult`: the children, the parsed page, the map from block index to the subject that the block created, and the map from name to subject. The snapshot is replaced as a whole, because reloads and write-backs run on different threads and must never pair the page of one parse with the subjects of another.
- **Write-back.** `MarkdownFile` is the `IConfigurationWriter` of the subjects on it. `WriteConfigurationAsync` finds the block of the edited subject through the map from block to subject. It walks up through `[Configuration]` properties for that, so a subject that is nested in a value of the `json` block is written with its block, and so is a subject that has no block yet, like a new cell of a grid and the widget in it, which are written with the block of the grid. The subject is serialized with `ConfigurableSubjectSerializer` without its slot properties, and the block writer puts single values on the head line and everything else into the `json` block. For every slot that is a list of subjects of a type, `MarkdownBlockReconciler` then inserts a block for a value that has none, after the last block of that slot (see [Editing in the Page Editor](../../administration/pages.md#editing-in-the-page-editor) for how it is written), and removes the block of a value that is gone. The writer writes nothing and returns `false` when the page cannot keep the change, for example when the values of such a slot are in another order than their blocks, or when the new text would change a block or text outside the lines of the change. It then reads the page again from its file, because the graph keeps the refused values and a later reload would give the blocks of the slot to them by position, so a value would take the block of another one. That read applies the configuration of the block and of the blocks inside it again, also where their text did not change, and reads the blocks around it in full, so that it reaches the block although their text did not change either.
- **Naming.** The configuration of a block is named by the property names of its type, on the head line and at every depth of the `json` block. Configuration files keep camelCase, and a page uses the property names, so that a page names a property the same way in an argument, in a path and in an expression. `ConfigurableSubjectSerializer` takes the naming as a `ConfigurationNaming` parameter of each call, with the naming of files as its default, and every call for a page passes `ConfigurationNaming.CSharpProperty`: creating, updating in place, checking a value and writing back. The keys that a parse remembers per subject to decide whether it can update in place, and the keys that a write-back records, therefore have the same naming. A property with an explicit JSON name keeps that name in files and has its property name on a page. The content parser checks the keys of the head line and the top level of the `json` block against the type and names the property when a key differs only in case. Below the top level the serializer skips a key it does not know, like in a file. In a file it also skips a value that does not convert, at every depth. On a page such a value is an error box: the content parser checks a value of the head line before the configuration is applied, and for the `json` block it passes a callback to `Deserialize` and `UpdateConfiguration` that receives every top level property the serializer skipped as a `SkippedConfigurationProperty`, also when the value failed deeper inside. The first one becomes the error of the block, and the subject is not used. A `null` that the property accepts is no skipped value.
- **Reload lock.** The reloads of one page run one after the other, because a parse changes the subjects it reuses in place. A write-back does not take the lock while it writes: the storage reloads the file as part of the write, on its worker, and the write-back waits for the write. A subject on a page must therefore never wait for a write or a reload of its own page while it is created or configured.
- **Write lock.** Every write of one page runs one after the other: a save of the page editor, the `ReplaceText` and `ReplaceContent` operations, and a configuration write-back.
  - A write-back and `ReplaceText` read and write the page in one step under the lock, so they never write over a change that finished just before them. Each write-back works from the snapshot the write before it left, so two saves of two blocks of one page both reach the file.
  - It is not the reload lock: it is held while the storage reloads the page as part of the write, and while a refused write-back reads the page again in its own flow.
  - Nothing in such a reload, such as the configuration of a subject on the page, may write the page, because that write would wait for the lock the write holds while it waits for the reload. Such a write is refused at once, with the message of the storage worker when it comes from work on that worker, and with `MarkdownFile.CallFromWithinWriteMessage` when it comes from within a write of the same page, such as the configuration a refused write-back applies when it reads the page again.
  - Once decided, the content is written and reloaded without the cancellation of the caller, so a cancelled reload cannot leave a parse snapshot of the old content behind.
  - A configuration file needs no lock of its own, because the worker serializes, reads and writes it in one item.
- **Unchanged blocks.** A reload applies the configuration of a block only when its text differs from the text that was last applied to the subject. When the whole block did not change, with its content and the blocks inside it, the reload keeps its subject as it is in memory, with its slot values and the subjects of the blocks inside it, and only gives those subjects to the blocks of the new parse. A value that is not saved yet therefore survives the reload that the save of another block of the page causes, also a value added to or removed from a slot: the save of its owner then inserts or removes its block. Until the owner is saved, the kept block still gives a removed value its block and its `#name`, which the save of the owner needs to find the block it removes. A save of that removed subject itself writes its block, and the read that follows applies the owner in full and puts a value for that block back into the slot. A value whose save failed is kept the same way: a reload of the unchanged file does not reset it, so the graph can differ from the file until the block changes. A block with an error box inside, and every block of a page with a lone carriage return, is always applied in full. Such a block loses a value that is added to one of its slots while the save of another block of the page runs: the reload inside that save applies the text of the slot again, and the save of the owner that waited for it finds nothing to insert and still returns `true`. A change of the block itself, in the editor or in the file, applies the text and drops what was not saved, also when the reload that applied it was canceled and the file has the earlier text again. A write-back counts as such a change for the block it writes and the blocks around it, so the read that follows applies them in full. Something elsewhere on the page can change how the content of a kept block renders, such as a reference link definition, the numbering of footnotes or the ids that make the anchors of equal headings unique. The reload then updates only the HTML in that block, and its configuration and slot values stay as they are in memory.
- **Graph ahead of the snapshot.** A reload changes the subjects it reuses before it publishes its snapshot, so for that time, and after a reload that failed once it had begun, the slot values of the graph do not belong to the blocks of the snapshot. A reload marks that time with a flag, and a write-back that would insert or remove blocks then is refused until the page has been read again. A write-back publishes its page and writes the file only over the snapshot that it started from. When a reload published in between, its text would undo that change, so it writes nothing and returns `false`, and the change is saved again.
- **On the worker.** A page is loaded and parsed on the worker of its storage, so what Following Changes in the Storage says about code on the worker holds for the content parser and for the subjects on a page. Nothing in a load calls an operation of that storage, and its size and time come from the listing of the pass and not from a call of the page. The read of the text is limited like a call on the storage. The parser creates, updates and releases a subject without the execution flow, and assigns the slots, the children of a fragment and the children of the page the same way, so that work a lifecycle handler starts there is not part of the pass.
- **Release.** A subject gets its context when it is created, which also starts its hosted service, and it leaves the context when the property that holds it lets it go. A subject that a parse created and that never reaches the page would therefore run forever: the subject of a block that ends as an error box, the slot values collected for such a block, and everything a parse created before it failed or was cancelled. The content parser records what it creates and hands these subjects to `ConfigurableSubjectSerializer.Release`, which detaches them with everything below them. It gets a new subject through a callback of `Deserialize` before the configuration is set, so that it also knows a subject whose configuration could not be applied. A release that fails is logged and does not stop the others. The checks that need no instance, such as an unknown slot name or content for a type without a default slot, run before the instance is created, so the common mistakes create nothing. A new subject that was already put into a reused subject is not released, because it is on the page through that subject.
- **Page scope.** `MarkdownFile` implements `IPathScope`. `SubjectPathResolverScopeExtensions` in `HomeBlaze.Abstractions` resolves relative paths and names from the nearest scope above a subject. See [Paths](../../administration/paths.md).

#### Updates in Place

`MarkupTemplateReader` accepts only markup that a browser builds exactly as written and that has no state of its own. A block with anything else is one markup string, which a value change replaces: it shows the same values, but its animations restart and a text selection in it is lost. The paragraphs of a page are blocks of their own, but from the first HTML element that is written as a block on, everything up to the next widget block is one block, so one such place affects all of it. These are the cases:

- **Tags that do not match**: an element without its closing tag, such as a `<li>` without `</li>`, tags closed in another order, or a tag that ends with `/>` outside of an `<svg>`, except for elements without content such as `<br/>`.
- **Elements in a place where a browser moves them**: such as a `<div>` in a `<p>`, or a `<tr>` directly in a `<table>` without a `<tbody>`.
- **Names in the wrong case**: SVG names need their exact case, such as `viewBox` and `linearGradient`, and HTML elements lower case.
- **A value where it is not text or a quoted attribute value**: such as `<div title={{ path }}>`, or in a comment or a `<style>` element.
- **A plain `&`** in an attribute of an element with a value in it, or in the text before a value, in place of `&amp;`. In an attribute this also holds for some rare character names, such as `&check;`.
- **A value in an `<img>`, a `<pre>`, a button or a form field**, which includes a Mermaid diagram with a value, or in an attribute with a prefix such as `xlink:href`, for which `href` works.
- **An element with a value in it that has a script attribute**: such as `onclick`. A `<script>` element anywhere has the same effect.
- **An element that is not made for text and graphics**: such as `<iframe>`, `<form>`, `<dialog>` or `<math>`, also without a value. A custom element such as `<my-element>` can stand next to values, but not hold one.
- **An expression with an error**.

The page editor and the preview next to it replace the whole block on each change.

### Unknown Types

A `.json` file becomes:

- the subject of its `$type` when that type can be created,
- an `UnknownSubject` when its `$type` cannot be created, with a reason: the type is not loaded (for example because the plugin providing it has not loaded yet), the loaded type does not implement `IConfigurable`, or creating the subject failed, with the error,
- an `UnknownSubject` with an empty type and the parse error and its line as reason when it is not valid JSON but contains `"$type"`,
- a `JsonFile` otherwise, including invalid JSON without a `"$type"` marker.

An `UnknownSubject` shows a warning icon, the `$type` value and the reason, in the browser, as a widget and on its own page, which is not listed in the navigation. It keeps the path the real subject would have (the file name without `.json`), so references to that path work once the type arrives. Third-party JSON files that use a `$type` property of their own also show as `UnknownSubject`.

The configuration writer never writes the file of an `UnknownSubject`, so it stays as authored until the real subject takes over. Only plaintext secrets are still moved to the secret store when the type is loaded, as in any JSON file of a loaded type. Its raw JSON can be edited and the file deleted like any other file. Saving it, or changing it on disk, creates the subject from the file again, which yields the real subject when its type can now be created. When the file still gives a placeholder, the `UnknownSubject` keeps its instance and takes over the new type name and reason, so the tree does not change.

When `TypeProvider` raises `TypesChanged` because types were added while HomeBlaze runs, for example by a [plugin provider](plugins.md#plugin-providers), each connected storage runs a pass (see [Following Changes in the Storage](#following-changes-in-the-storage)) that upgrades what the new types make a difference for, after it has looked at changed files:

- An `UnknownSubject` with a type name is replaced by the real subject at the same path when its type can be created now. A placeholder with an empty type, from invalid JSON, only changes when its file changes.
- A value that a subject skipped, see [Values That a Subject Did Not Take](#values-that-a-subject-did-not-take), is applied once all types it needs are loaded, and one whose constructor threw is tried again. The pass moves the plaintext secrets in the value to the secret store, sets that property and calls `ApplyConfigurationAsync`. It sets no other property, so unsaved changes and the subjects in the other properties stay. A change of the property itself that could not be saved is replaced by the value of the file.
- A markdown page is parsed again when it has a block whose type is loaded now.
- A file of an extension whose type is loaded now gets the subject of that type.

A pass that fails is retried as any other, and the next pass then does the upgrade. A file that cannot be read during the upgrade, such as one that is in use, counts as such a failure: at most three retries, 5 seconds apart, and after them every further pass tries again. Until it can be read, each of these passes also reads the other placeholders again. The storage defers startup completion until the first of these passes has finished, so a subject that waits for startup sees the real subjects, see [Bootstrap Sequence](plugins.md#bootstrap-sequence). Once startup has completed, the log has one warning for each file that still misses a type.

### Subject Files vs Documents [Implemented]

Files in storage become subjects in the knowledge graph through two different paths:

- **Subject files**: `.json` files with a `$type` discriminator are deserialized into typed subjects (e.g., `Motor`, `OpcUaServer`). The file is the persistence format; the subject is what appears in the graph. Only `[Configuration]` properties are persisted.
- **Documents**: all other files (Markdown, PDFs, images, plain JSON without `$type`) become document subjects (`MarkdownFile`, `JsonFile`, `GenericFile`, or custom types via `[FileExtension]` plugins). The file content is the document itself, visible as-is in the knowledge graph.

Documents are browsable in the subject tree, editable in the Blazor UI (Monaco editor for text files), and accessible via MCP tools: `browse` or `search` finds them, and `invoke_query` reads them, for example `ReadEvaluatedContent` of a Markdown page. Markdown files can also be changed through `ReplaceText`, `ReplaceContent` and `CreateMarkdownFile`, which write through the same path as the editor but leave blocks, other than layout blocks for agents with `edit_page_layout`, and other active content to the page editor, see [Changing pages](../../administration/ai-agents.md#changing-pages). JSON and other files have no such operations. Linking documents to other subjects (e.g., "this PDF is the manual for motor CNC-01") is done with the links of metadata, see [Notes, Links and Tags](../../administration/metadata.md#notes-links-and-tags).

## Subject Configuration [Implemented]

Subjects marked with `[Configuration]` properties have their settings persisted to JSON files via `IConfigurationWriter`. On startup, `RootManager` loads the root configuration and instantiates the subject tree.

The `[State]` attribute marks runtime-only properties that are not persisted.

`IConfigurationWriter` forms a chain resolved via the subject's parent hierarchy: the nearest parent that implements `IConfigurationWriter` handles persistence. This allows different storage containers to own different subtrees.

A storage container stores one subject per JSON file, so a subject nested in that file's configuration through `[Configuration]` properties, such as a cell of a grid layout, is written by rewriting the whole file. A markdown page rewrites the block of the subject instead, see Write-back under [Markdown Pages](#markdown-pages-implemented). A writer returns `false` when it wrote nothing, because it stores no configuration that contains the subject or is not connected, and its caller has to report that instead of success. `RootManager` writes the root configuration file one save at a time, so two saves of the root at once neither fail on the open file nor let the earlier state overwrite the later one.

### Values That a Subject Did Not Take

A configuration property is skipped as a whole, and keeps its default or, when the file is read again, its value, when the value in the file cannot be applied: it needs a type that is not loaded, such as a grid with a widget of a plugin, the constructor of a nested subject throws, the setter of the property rejects it, or it does not convert. The other properties are set, `ApplyConfigurationAsync` runs, and the log names each skipped value.

What a subject did not take from its file stays in the file. Every save writes a skipped value back as it was read, after the other properties, for as long as its property has the value it had after the file was read. When the property was changed since, the file can hold only one of the two values:

- **A value that does not convert or that the setter rejects** is replaced by the change, which is how it is corrected in the UI.
- **A value that needs a missing type, or whose constructor threw,** may still be applied later, so the save throws and writes nothing. The UI shows the message, and an operation that saves fails or logs it. That includes a change inside the property: while a widget that was added to a grid by hand cannot be created, no change of another cell of that grid can be saved. Reading the file again does not reset this. Added types do, because the value is applied then, see [Unknown Types](#unknown-types).

`Root.json` is kept the same way. It is read only at the start, so its skipped values can apply only after a restart, and a value of a plugin type never applies there. On a page, the block with a value that cannot be applied is an error, and its text stays as it is.

The same holds when the subject is created, for a new file or after a restart: it is created without the skipped values, so a device whose password in the file is rejected starts without a password until the file is corrected. Only when the constructor of the file's own type throws does the file give an `UnknownSubject` instead, and it is not written.

A subject must not fill a configuration property on its own after its configuration was read, such as with a default child when it starts. That counts as a change of the property.

## HA and Multi-Instance Storage [Planned]

For single-instance deployments, local filesystem storage is sufficient. For HA pairs and multi-instance topologies, both nodes need access to the same persistent files.

**Current state:** each node has its own local filesystem. No shared storage is implemented.

**Planned approach:** use `FluentStorageContainer`'s pluggable backends to point HA pairs at shared storage (Azure Blob, S3, or similar). The storage abstraction already supports this. The missing pieces are:
- Ensuring concurrent read/write safety when two nodes share a backend
- File locking or optimistic concurrency for configuration writes
- Change notification across nodes (filesystem watcher only works locally; shared backends need a different notification mechanism)

## Backup and Disaster Recovery [Planned]

### Why This Architecture Is Resilient

The "recover from source of truth" model means most data does NOT need backup for disaster recovery. Live state (property values, device status, derived properties) is never persisted: it is recovered automatically from external devices and peers on restart. This eliminates the largest and most complex category of data from the backup problem.

### What Needs Backup

| Data | Recoverable without backup? | Risk if lost |
|------|----------------------------|-------------|
| Subject configuration (JSON) | No | Must reconfigure all subjects manually |
| Knowledge files (Markdown, documents) | No | Operational documentation and runbooks lost |
| Metadata (`.metadata.json` files) | No | Titles, icons, order, notes, links and tags lost |
| Plugin configuration | No | Must reconfigure plugin list and feeds |
| Time-series history | **No: this is the critical one** | Historical data is generated locally and cannot be recovered from devices. Once lost, it is gone |
| Live state (property values) | **Yes**, recovers from devices/peers | No backup needed |
| Audit trail (when implemented) | No | Compliance and debugging history lost |

### What Does NOT Need Backup

- **Property values and device state**: recovered from field devices (satellites) or WebSocket Welcome snapshots (central/standby)
- **Derived property values**: recomputed automatically from their dependencies
- **Connector state**: reconnection re-establishes subscriptions and reads current values
- **In-memory change queues**: transient by design; new changes flow immediately after restart

### Backup Approaches by Backend

| Backend | Backup Approach | Restore |
|---------|----------------|---------|
| Local filesystem | File copy, rsync, or filesystem snapshots | Copy files back, restart instance |
| Azure Blob / S3 | Provider-native snapshots and versioning | Restore from snapshot, restart instance |
| PostgreSQL | `pg_dump` or continuous archiving with point-in-time recovery | `pg_restore` to target state, restart instance |
| GitOps | Already versioned: every change is a commit | `git revert` or `git checkout` to any previous state |

Time-series history has its own backup story, depending on the history sink:

| History Sink | Backup Approach |
|-------------|----------------|
| SQLite | File copy (while idle) or SQLite `.backup` command |
| InfluxDB / TimescaleDB | Native backup tools (`influx backup`, `pg_dump`) |
| File-based | File copy |

### Disaster Recovery Procedure (All Nodes Lost)

No special DR mechanism is needed beyond restoring persisted files. The architecture handles the rest:

1. Restore configuration, knowledge files, and plugin config from backup to new nodes
2. Restore history sink data from backup (if available)
3. Start instances: subjects are instantiated from restored configuration
4. Connectors reconnect to field devices and recover current live state automatically
5. Central receives Welcome snapshots from reconnecting satellites
6. System is fully operational; only history between last backup and disaster is lost

### Data Loss Window

The only unrecoverable data loss in a disaster is:
- **Configuration changes** made since the last backup (new subjects, setting changes, metadata)
- **Time-series history** recorded since the last history backup
- **Audit trail entries** since the last backup (when implemented)

Live state has zero data loss: it recovers to the current device state, not the backup-time state.

## Key Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| No live state persistence | Recover from source of truth | External world (devices, peers) is authoritative. Avoids stale state. Individual subjects may cache last known state locally as an implementation detail (e.g., restore from history or file in `ExecuteAsync` before device reconnects), but the platform does not prescribe or automate this |
| Storage abstraction | `IStorageContainer` with FluentStorage backends | Pluggable without code changes; local filesystem for dev, cloud storage for production |
| File format | JSON for configuration, Markdown for knowledge | Human-readable, diffable, version-controllable |
| Configuration vs state | `[Configuration]` (persisted) vs `[State]` (runtime-only) | Clear developer intent, explicit persistence boundary |
| Configuration writer chain | Resolved via parent hierarchy | Different storage containers can own different subtrees |
| Metadata storage | Separate `.metadata.json` files | Decoupled from subject configuration, applied again on restart, see [Metadata](metadata.md) |

## Open Questions

- Shared storage concurrency model for HA pairs (locking, optimistic concurrency, conflict resolution)
- Change notification across nodes when using shared cloud backends
- Configuration migration strategy when subject types change across versions (see [Upgrade and Migration](upgrade-and-migration.md))
- Schema and validation of annotations and other custom metadata keys, see [Metadata](metadata.md#planned)
- Configuration sync between instances (should central know satellite configs?)
- Backup and restore procedures for each storage backend
