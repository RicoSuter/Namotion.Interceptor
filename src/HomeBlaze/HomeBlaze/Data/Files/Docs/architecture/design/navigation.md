---
title: Navigation
navTitle: Navigation
status: Implemented
---

# Navigation Design

## Overview

The sidebar and the top bar of every browser tab show one shared navigation tree. `NavigationTreeService` builds it from the subject graph, keeps it as an immutable `NavigationTree`, and builds it again only when something a build read may have changed. One build serves all tabs, and an open tab costs nothing while nothing changes: no walk, no allocation, no timer.

## The Tree

- **One walk per structure change.** A build walks the graph below the root only when its structure changed since the last walk, see [Kept Structure](#kept-structure), and then once, with explicit stacks so that a deep graph cannot overflow the stack. A browsable subject becomes an entry when it is a page or has a page below it. Entries are keyed by their canonical path, a subject reached through several properties is listed once, and the entries of a folder follow its child order.
- **Few reads.** The location (sidebar or top bar) is read only of subjects that are pages or have a page below them, and the title and the icon only of entries. Every build reads them again, and the child order of each folder. Device subtrees without pages are never read beyond their structure.
- **Shared instances.** The tree is immutable. A node that shows the same as in the previous tree is the same instance, and a tree that shows the same as the published one is not published again.
- **Publishing.** The tree is published through an intercepted property of a holder in a context of its own, so observers of the graph's changes, such as connectors and the history, never see it. The menu and the top bar read it in their render, and Blazor component tracking renders them again when a new tree is published. Home reads it once, when it opens, to find the start page. A folder of the menu skips a render that its parent causes while its node, its expansion and the current page are unchanged.
- **One root.** The service follows the root of its first request for its lifetime. A request for another root throws.

## What Is Followed

- **Recorded reads.** A build runs under a read recorder. It subscribes inline to each intercepted property it reads before the value is read, so that a write after the read is always delivered, and releases what the last build did not read. A title computed from other properties, such as `Title => Name`, is followed through the read of `Name`. The number of subscriptions grows with the size of the menu, not of the graph.
- **Structure.** Attaching, detaching or moving a subject and adding a property at run time are not property reads. A build reads `SubjectPathResolver.PathsVersion` first, which is bumped on each of these changes. The resolver's lifecycle handler runs after the registry's, so the bump comes after the change is visible in the registry, and the build it triggers sees the change. The navigation depends on this bump following every structural change.
- **Consistency.** A build is a seqlock reader of `ISubjectRegistry.StructureVersion`. A build that started during a structure change, or overlapped one, may have seen part of it. Its tree is published like any other, because it is still better than the previous or an empty one, and it schedules the next build with the normal timing, which shows the change once the writes settle.

## Kept Structure

The builder keeps the structure of its last walk between builds: the root and every browsable subject that is a page or has a page below it, each with whether it is a page, whether a page is below it, and its children that are such subjects, with their key, their canonical path and whether they become an entry. The walk reads no intercepted property but `PathsVersion`, and it computes nothing from one.

- **Reused while the structure is unchanged.** A build walks again unless the root, `PathsVersion` and `StructureVersion` are those read before the last walk, and that structure version was even. Attaching, detaching or moving a subject changes both versions, so the next build walks. A title, location or child order change reuses the structure and builds the tree from it without a walk.
- **Never torn.** A walk that overlapped a structure change is kept under the versions read before it, which never come again because the structure version only grows, so the next build walks again. A walk that throws leaves no structure behind.
- **Nothing derived from an intercepted property.** The title, the icon, the location and the alignment of each entry, the child order of each folder and whether a folder has pages in the sidebar, which follows from the locations, are computed again in every build. Those reads run under the recorder, which is what keeps their properties followed: a value kept from an earlier build would not be read, so the build would not follow it, and its next change would go unnoticed.
- **Types are kept with it.** Whether a type is browsable or has a page component is part of the structure and is not followed. A plugin loaded at run time brings its types with new subjects: each placeholder of a plugin type is replaced by a subject of that type, which is a structure change, so the next build walks. A plugin that only adds a page component for a type already in the graph shows with the next structure change. Unloading a plugin at run time, which is planned, must drop the kept structure, not only schedule a build, see [Plugins](plugins.md) item 5.
- **Memory.** The structure holds the subjects of its nodes until the next walk, which follows every structure change, so a detached subject is released by the build that shows its removal.

## Timing

A change only counts on the writing thread: it increments a counter and arms a timer once per batch of changes, without a lock of the service, an allocation or a build. Arming the timer takes the timer's own lock, once per batch. The options are `NavigationTreeOptions`, read once when the service is created.

- **Leading edge.** The first change at or after the end of the gap after the last build is built right away; the timer fires after 1 ms, so that the build never runs on the writing thread. Such a change, for example a page added after a quiet period, shows within milliseconds. A change within the gap waits for it, as below.
- **Debounce.** Changes that come while a build is pending, or within the gap after a build, are built together once the graph is quiet for `Debounce` (50 ms), at most `MaximumDelay` (2 s) after the first change of the batch.
- **Adaptive gap.** The gap from the end of a build to the start of the next one is the longer of `MinimumGap` (100 ms) and 20 times the shorter of the last two builds, that second part at most 30 s, so that slow builds cannot stall the menu for long. Builds of up to 1.5 s so take at most about 5% of one core; longer builds take more. A walk of about 0.33 s over a million subjects gives a gap of about 6.6 s. The first build, which runs cold, does not count. The gap wins over `MaximumDelay`.
- **Back-off.** A build that throws as a whole, for example because publishing it throws, keeps the previous tree and is retried after the longer of the gap and `Debounce`, which doubles with each further consecutive failure up to 30 s.

## Failure Isolation

The title, the icon, the location and the alignment of an entry come from code of the subject, such as a title getter. A read that throws costs the entry only that value, not the tree: it falls back to the formatted key or the type name, the default icon, the sidebar and left alignment. The failure is logged once until a build reads the subject without failing. The properties read before the throw stay followed, so the entry shows its real values after the next change of one of them.

## Not Followed

- **Types.** Whether a type is browsable or has a page component is read only when the structure is walked. Plugin providers load plugins at run time, and the subjects of the new types arrive with a structure change, but a page component that a plugin adds for a type already in the graph shows with the next structure change. Unloading a plugin at run time would have to mark the tree stale and drop the kept structure, see [Kept Structure](#kept-structure) and [Plugins](plugins.md).
- **State that is not intercepted.** A title or an icon computed from such state shows with the next build for another reason.
- **Renders without component tracking.** The menu and the top bar update only where Blazor component tracking records their reads, which is in interactive renders. A prerendered page shows the tree of its request.

## Cycles

A folder that is reached again below itself, as in a cycle of the graph, is a leaf without children in the tree, so that the tree is finite. Whether a subject has a page below it is exact within a cycle, because the walk computes it per strongly connected component. A subject has the same children wherever it appears, so the leaf can also show where the cycle is entered a second time.

## Diagnostics

Each build logs at debug level its duration, whether it walked the graph, whether it overlapped a structure change, whether it published a new tree, and the number of followed properties.
