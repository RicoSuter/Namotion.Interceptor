# Lifecycle Interceptor: Internal Design

This document describes the internal concurrency model and data structures of `LifecycleInterceptor`. For user-facing documentation, see the [Tracking](../tracking.md) documentation.

## Overview

`LifecycleInterceptor` tracks which subjects are part of the object graph. When a structural property (ObjectRef, Collection, Dictionary) is written, the interceptor diffs the old and new values to determine which child subjects were added or removed, then fires attach/detach lifecycle events. These events drive downstream systems like the `SubjectRegistry` (which maintains a flat index of all subjects) and change tracking.

The fundamental challenge is **concurrency**: multiple threads can write structural properties simultaneously, and the interceptor must maintain consistent state without losing track of subjects (memory leak) or double-attaching them.

## Data Structures

```
_attachedSubjects: Dictionary<IInterceptorSubject, HashSet<PropertyReference>>
```

Tracks which subjects are currently in the graph and via which property references they are attached. A subject can be referenced by multiple parents (e.g., the same child in two collections). The `HashSet<PropertyReference>` tracks all references; when the last reference is removed (`isLastDetach`), the subject's children are recursively detached.

```
_lastProcessedValues: Dictionary<PropertyReference, object?>
```

The lifecycle's **private ledger** of what it has actually processed for each structural property. This is the key data structure that enables correct concurrent behavior. It is decoupled from the backing store, which can be mutated at any time by concurrent `next()` calls outside the lock.

Both dictionaries are accessed exclusively under `lock (_attachedSubjects)`.

### Per-subject attachments

A subject can be attached to several lifecycle interceptors at once, one per graph. `SubjectLifecycleAttachments` keeps, in a state object in the subject's data that also holds the subject's reference count, the set of lifecycle interceptors the subject is attached to, as an immutable value (none, or an array of the interceptors, where a subject in one graph holds that interceptor's own one-element array) that every change replaces by compare-and-swap, compared by reference, so neither reads nor changes take a lock. The state object is created at the subject's first attach and never removed, so an attach or detach finds it with one lock-free lookup. An interceptor adds itself before it reads the subject's structural properties and attaches its properties (when the subject is attached as a root, or on its first reference), which the check for a [write that missed the attach](#write-that-missed-the-attach) relies on, and removes itself before it detaches them (when the subject is detached as a root, or loses its last reference).

Derived properties use it to stay attached while their subject is in any graph. While an interceptor detaches a subject's properties, the property detaches it issues do not detach derived properties. Afterwards, also when a lifecycle handler threw, the interceptor checks whether the subject left its last graph, and if so detaches every derived property of the subject, whether or not its own context has derived change detection. A subject of a type without any derived property data (`DerivedPropertyTypeGate`) has nothing to detach and skips both steps. Each of those detaches checks again under the derived property's lock, because another interceptor may attach the subject in between. See [Detach and Attachments](tracking-derived-properties.md#detach-and-attachments).

## The Concurrency Model

### The constraint

`WriteProperty` implements the `IWriteInterceptor` interface. It must call `next(ref context)` to propagate the write through the interceptor chain to the backing store. This call **cannot** be inside the lock because downstream interceptors may perform arbitrary work (I/O, notifications, other locks). The lock is acquired only after `next()` returns.

This creates a race window:

```
Thread A: next() writes to backing store ──────── [WINDOW] ──────── acquires lock
Thread B:           next() writes to backing store ── acquires lock ── releases lock
```

During this window, Thread B can complete an entire `WriteProperty` cycle, changing what's in `_attachedSubjects` and `_lastProcessedValues`. Thread A must handle this gracefully.

### Why the backing store is unreliable as a baseline

After `next()` writes value X to the backing store and before the lock is acquired, another thread can call `next()` and overwrite X with Y. When Thread A reads the backing store inside the lock, it sees Y (not X). If the lifecycle used the backing store as its "old value" baseline, it would diff the wrong pair of values, potentially missing detach operations or double-attaching subjects.

### The solution: `_lastProcessedValues`

`_lastProcessedValues` records what the lifecycle **last processed** for each structural property. It is only updated inside the lock, so it always reflects the lifecycle's actual state. `WriteProperty` uses it as the diff baseline:

- **Old value** = `_lastProcessedValues[property]` (what we last processed, stable and under our control)
- **New value** = re-read from backing store (what is actually there now, which may reflect another thread's write)

This asymmetry is the key insight: the old value comes from our private ledger, the new value comes from the shared backing store.

## Entry Lifecycle of `_lastProcessedValues`

### 1. Seeded on attach

When a subject enters the graph via `AttachSubjectToContext`, `TrySeedLastProcessedValues` reads each structural property's current backing store value and stores it, before the first child is attached:

```
_lastProcessedValues[(subject, "Collection")] = current collection reference
_lastProcessedValues[(subject, "ObjectRef")]   = current child subject
```

This establishes the initial baseline. Without seeding, the first `WriteProperty` would fall back to `null` (meaning "nothing was ever processed"), which triggers a full diff against the backing store. That is correct but slightly more work than diffing against a known baseline.

### 2. Updated on every structural write

In `ReconcilePropertySubjects`, which `WriteProperty` calls under the lock, the entry is set to the new value after the diff and its attach and detach operations (see [The Parent-Dead Check](#the-parent-dead-check)). This records: "I just processed this value. Next time, diff against this."

### 3. Read as the diff baseline

On the next write of the same property, in `ReconcileProperty`:

```csharp
// lastProcessed is null when nothing was ever processed for this property
_lastProcessedValues.TryGetValue(property, out var lastProcessed);
```

The fallback to `null` handles the rare case where no entry exists (e.g., the first write of a property that was added to the subject after its attach). Using `null` rather than `context.CurrentValue` is important: `context.CurrentValue` reflects what is *in the backing store*, not what the lifecycle *actually processed*. If the property already contains children that were never attached, `context.CurrentValue` would make them look "already processed", causing `ReferenceEquals` to skip re-discovery. `null` honestly represents "nothing was processed" and ensures the diff discovers all children in the backing store.

### 4. Read during detach (instead of backing store)

When detaching a subject, we need to find its children to recursively detach them. `DetachSubjectFromContext` and `DetachFromProperty` read from `_lastProcessedValues` instead of the backing store:

```csharp
// DetachFromProperty (isLastDetach path)
if (_lastProcessedValues.Remove(subjectProperty, out var lastProcessed) && lastProcessed is not null)
{
    FindSubjectsInProperty(subjectProperty, lastProcessed, ...);
}
```

This is critical because a concurrent `next()` may have written an unattached child to the backing store. `_lastProcessedValues` tells us what was *actually attached*, which is exactly what we need to *detach*.

### 5. Removed on detach

`DetachFromProperty` takes the subject out of `_attachedSubjects` and its entries out of `_lastProcessedValues` before any handler runs, so a write that a handler makes to the released subject is skipped. `DetachSubjectFromContext` does the same with the entries of a subject that is not attached, such as a root whose attach failed.

A root is different, because it stays attached until its children are detached. Its entries stay as long: a write that a handler of a detached child makes to the root is then compared with the children the root had. Without the entry every child in the new value would look new and be attached again. A known limitation: a child that such a write adds to the root is attached and not detached with it.

`DetachSubjectFromContext` also runs inside `DetachFromProperty`, when `ContextInheritanceHandler` removes the context of the released subject. The entries are gone then, so it reads the backing store and detaches those children while their parent still reaches the graph. A child found there that was never attached for this property is ignored.

## The Parent-Dead Check

The parent can leave the graph before or while its write is reconciled, so the reconciliation checks twice whether it is still attached.

**Before the diff.** A write is skipped when the property has no entry and its subject is not in `_attachedSubjects`:

1. Thread B: `next()` writes a new child to the backing store
2. Thread A: detaches the parent, with the old child from `_lastProcessedValues`, and removes its entries
3. Thread B: acquires the lock and finds the parent detached

Nothing is left to do, so the new child is neither attached nor detached and no handler runs for it. Attaching and undoing it would not be neutral: the handlers come from the context the parent has now, which is the one of another graph when thread A moved the parent there. The undo would then remove the child from that graph, where the attach of the parent had just added it.

A root is in `_attachedSubjects` only after its children attached, or when a handler of a child removes its context. Until then the entry tells whether its attach has read the property. If it has, the write is reconciled like any other. If not, it is skipped, because the attach reads the value itself.

**After the diff.** A handler that runs while a child attaches can detach the parent on the same thread, which finds the old entry in `_lastProcessedValues` and not the new child:

```csharp
ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(_lastProcessedValues, writtenProperty);
if (!Unsafe.IsNullRef(ref entry))
{
    entry = newValue;
}
else if (_attachedSubjects.ContainsKey(writtenProperty.Subject))
{
    _lastProcessedValues.Add(writtenProperty, newValue); // the property was added after the attach
}
else
{
    // detach the children this write attached
}
```

The detach removed the entry, so the update of the entry finds out without another lookup. Without this check, the child of a root that a handler detached would stay attached, and a new entry would keep the detached parent alive. Both are memory leaks.

## Changes While the Children Attach

A lifecycle handler that runs for a child can write the properties of the subject whose children attach now, or attach the subject a second time: as a child of its own child, or to another context. The attach read the properties before, so it may hold children that are no longer in them. Every such change is part of a reconciliation or a context detach, which count `_lastProcessedValuesVersion` up. `TryAttachChildren` compares it after the properties are read and after every child, and does nothing else while it stays the same.

When it changed, `TryReconcileChildren` takes over and goes through the structural properties one by one. The entry always names the children that the lifecycle attached or is about to attach, so it reads the property, attaches the children in it that are not attached yet, and compares the entry with that value after every child:

- **The entry holds another value.** The rest of the old value is not attached. The property is read again and gone through from the start, because the diff of the write took children that both values hold for attached.
- **The entry is gone.** A handler released the subject. No further child is attached, and a root is not attached again.

A second attach finds the entries of the first one, so it uses `TryReconcileChildren` as well and reconciles each property from its entry. This also covers a write that waits for the lock, whose value it reads. A handler must not write a property that is being reconciled (see the remarks of `WriteProperty`). A property whose children attach for the first time is not one of these, so a handler may write it. One that a second attach reconciles is, and so is one that another thread wrote while its children attached.

## Write That Missed the Attach

A write chooses its interceptors before its value lands: a subject without a context is written directly, and a chain is resolved from the context the subject has when the write starts. When another thread attaches the subject in between, the write passes no lifecycle interceptor (or only those of the old graph, when the subject moves to another one), and its value may land after the attach read the property:

1. Thread B: `node.Child = child` finds `node` without a context (or with one that reaches no lifecycle interceptor)
2. Thread A: `root.Child = node` attaches `node` and seeds `_lastProcessedValues` with the old value of `Child`
3. Thread B: the value lands, outside every chain of the lifecycle

The attaching thread cannot detect this, because B can stop before step 3 for any length of time. The writing thread therefore checks after its value landed. The write observer gets every write, with a flag (`PropertyWriteObservation.MayHaveMissedInterceptors`) that is set for a type that can hold a subject when the subject had no context or its context state changed while the write ran. For such a write, `SubjectLifecycleAttachments.ReconcileMissedWrite` lets every interceptor the subject is attached to reconcile the property like a write that passed it: under its lock, from `_lastProcessedValues` to the value in the backing store. A reconciliation too many finds nothing to do.

No interleaving is missed, because each side stores before it reads, and an attach that finds an entry reconciles from it (see above):

- **No context.** The attach adds the interceptor to the attachments (interlocked) before it reads the properties. The writer stores the value, executes a full fence (W2 of [The Version Protocol](tracking-derived-properties.md#writing-w1-to-w5)) and reads the attachments. Either the attach reads the new value, or the writer finds the attachment.
- **Context changed.** The attach publishes the new context state and adds the attachment before it reads the property, which enters the subject's `SyncRoot`. The value lands under the same lock, and the writer compares the state afterwards. If the attach read the property first, the writer's lock acquisition makes the new state and the attachment visible. This is why a write with a context whose type can hold a subject reads the context state before and after its chain, but needs no fence of its own.

A property without an entry in `_lastProcessedValues` is skipped. The writer waits for the lock, so for another thread's attach this means that the subject was detached again. For an attach on the same thread, where a lifecycle handler made the write before the subject inherited the context, it means that the attach has not read the property yet and will read this value itself. Reconciling it here would attach the child without handlers, since the subject has no context to take them from.

Only the graph is reconciled. The change is published only by the interceptors the write passed: to no one when the subject had no context, to the observers of the old graph after a move. Derived properties that read the property are recalculated, see [The Version Protocol](tracking-derived-properties.md#the-version-protocol). A write inside a transaction that holds a pending value for the property reconciles to that value, like an attach inside the transaction, which reads it as well.

## Concurrency Scenarios

### Two threads write the same property

1. Thread X: `next()` writes X to backing store
2. Thread Y: `next()` writes Y (overwrites X)
3. Thread X acquires lock: old = `_lastProcessedValues`, new = re-read backing store = Y
   - X effectively processes Y's write. `_lastProcessedValues = Y`
4. Thread Y acquires lock: old = Y, new = Y → `ReferenceEquals` → early return (no-op)

Thread X processes Thread Y's write; Thread Y becomes a no-op. Correct and efficient.

### Write races with parent detach

1. Thread A: detaching parent → `_attachedSubjects.Remove(parent)`
2. Thread B: `next()` wrote new child to backing store (before lock)
3. Thread A: reads `_lastProcessedValues` → detaches old children → removes entries → releases lock
4. Thread B: acquires lock → the parent is not in `_attachedSubjects` → returns, the new child is never attached

No leak. If the parent moved to another graph, the attach there reads the new child from the backing store.

### DetachSubjectFromContext races with child property write

1. Thread A: `DetachSubjectFromContext` → `TakeSubjectsInProperties`
   - Reads `_lastProcessedValues` (the actually-attached children), detaches them
2. Thread B: waiting for lock (already ran `next()` on a child's property)
3. Thread A: finishes, releases lock
4. Thread B: acquires lock → the written subject is not in `_attachedSubjects` → returns

No leak.

## Lock Ordering

Two locks serialize the lifecycle and the registry:

1. `_attachedSubjects` in `LifecycleInterceptor`
2. `_knownSubjects` in `SubjectRegistry`

Acquisition order is always: `_attachedSubjects` → `_knownSubjects`. The `SubjectRegistry` never calls back into `LifecycleInterceptor` while holding `_knownSubjects`. No deadlock is possible.

Below those two sit the registry's per-object locks: `_children` on each `RegisteredSubjectProperty` and `_lock` on each `RegisteredSubject`. Every change to children and parent entries takes them inside `_knownSubjects`, on attach and detach and when a write moved a kept subject (`IChildIndexHandler`, implemented by `SubjectRegistry`). A `_lock` may be taken while `_children` is held, never the reverse. Readers take each of these locks on its own and never nest them.

The `_attachedSubjects` lock is re-entrant (C# `Monitor`). `WriteProperty` may trigger lifecycle handlers that write to *other* properties, re-entering the lock. Each property has its own `_lastProcessedValues` entry, so there is no interference. Handlers must NOT write to the *same* property being reconciled. This is a documented contract requirement.

Under `_attachedSubjects` the lifecycle also takes the per-property lock of a derived property, which its attach and detach take briefly and under which only leaf locks are taken. Nothing that runs under a derived property's lock takes `_attachedSubjects`, because derived getters and publications never run under it (see [Lock ordering](tracking-derived-properties.md#lock-ordering-and-deadlock-freedom)).

No change is delivered and no derived property is recalculated or published on a thread while it holds a lifecycle lock, of any graph: that work waits in the [post-lock queue](#post-lock-queue) until the lifecycle operation completed. Nor does the operation signal a recalculation in flight on another thread (see [Attach](tracking-derived-properties.md#attach)), so no work that the operation raised runs before it is announced. Another thread that evaluates a derived property concurrently, for a request of its own, can still read state written under the lock and publish it before the operation is announced. Application code that still runs under the lock: the lifecycle and property lifecycle handlers, the `SubjectAttached` and `SubjectDetaching` events, the callback of `TryRunWhileAttached`, the evaluations of a derived property at its attach (the first value and the re-evaluations that follow it; consumers read the value while the subject attaches), and what a write made by one of them runs inside its write chain (interceptors, the generated `On<Property>Changed` hook and `RaisePropertyChanged` of the written subject). These must not block or take locks, see [Handler Requirements](../tracking.md#handler-requirements). So an observer that holds a lock of its own (for example the dispatch lock of the synchronized change observable) while it makes a structural write cannot deadlock with a thread whose handler writes under the lifecycle lock: that write's delivery, which needs the observer's lock, waits until the handler's thread released the lifecycle lock.

## Derived Properties Under the Lock

Derived property tracking hooks into the lifecycle at two points: the lifecycle attaches and detaches derived properties, and a derived getter can write a property that the lifecycle reconciles.

**Recording is suspended while the lifecycle reconciles.** A getter's write of a subject-typed property is reconciled on the evaluating thread: `WriteProperty` reconciles it, and attaching a subject runs its handlers. The reads of that reconciliation and of the handlers it calls (registry lookups, parent tracking) are not dependencies of the getter. `AttachSubjectToContext`, `DetachSubjectFromContext`, `ReconcileMissedWrite` and the reconciliation in `WriteProperty` therefore suspend the derived recording of the thread while they hold the lock, by pushing an inert recorder frame when a recording runs. `TryRunWhileAttached` does not, since its callback reads nothing on behalf of a getter. A derived property attached during the reconciliation pushes its own frame, so its first evaluation records its own reads normally. The work that the post-lock queue runs after the operation is suspended the same way, since it arises from the reconciliation.

## Post-Lock Queue

`PostLockQueue` defers the work that arises while a thread holds a lifecycle lock until the operation that took the lock completed, so it runs outside every lifecycle lock. It is per thread and needs no synchronization.

**Lock count.** Each of the five lock entries of `LifecycleInterceptor` (the reconciliation of a structural write, `ReconcileMissedWrite`, `AttachSubjectToContext`, `DetachSubjectFromContext`, `TryRunWhileAttached`) counts the lifecycle locks the thread holds, before it takes its monitor and again after it released it. The count covers the locks of all graphs: a handler that attaches a subject to another graph (for example through `ContextInheritanceHandler`) takes a second lock and counts it.

**Anchor.** The lock entry that raises the count from 0 to 1 decides when the queued work runs. In `WriteProperty` and `ReconcileMissedWrite`, the write becomes the anchor: its depth on the thread (`PropertyAccessObservation.WriteDepth`, 1 for the outermost write) is recorded, and the queued work runs when that write completes, after its whole chain announced it. Otherwise the release of the lock that made the count 0 again is the anchor. A second lifecycle interceptor in the same chain (aggregated contexts) takes its own lock for the same write after the first released it; it finds the anchor depth of the running write and shares its segment. The anchor write is completed by the write observer of Tracking (`TrackingWriteObserver`); if another write observer was installed in its place, the release of the lock is the anchor instead.

**Queued work.** While the count is not 0:

- `PropertyChangeInterceptor` builds the `SubjectPropertyChange` (final value, both timestamps, origin, revision) and resolves its listeners and channels at write time, exactly as for an immediate delivery, and queues only the delivery. A listener subscribed after the write is not owed it. A structural write made under the lock reserves its place in the queue before its chain runs, so it is delivered before the writes that the handlers of its own reconciliation make; a slot whose write did not land, or had no consumers, stays empty and is skipped.
- A recalculation request (from the write observer, from an attach that hands a pending request over, or from `RecalculateDerivedProperty`) is queued instead of running. A segment keeps one entry per derived property. The entry records the property's attach count (when it is queued, or for a request that an attach hands over, when the attach decided it), and the drain drops it when the property was attached again since, by another thread or by work of a nested segment: that attach evaluated after the request's cause, and the request would only publish its value again with an older timestamp.

**Segments.** Anchors nest: while the anchor write of a segment is announced, an observer can make another structural write or attach a subject, which is an anchor of its own. The queue is therefore a stack of segments, one per anchor that queued work, created when the first work is queued. Requests go to the innermost segment, and an anchor drains only its own. The deliveries of all segments are one list per thread, in write order. An anchor write's segment waits after its lock was released until the write completed, so the anchor write is announced first; a release anchor drains at the release. Because the count is 0 whenever an anchor completes, a segment always drains outside every lifecycle lock.

**Drain.** A segment is removed from the stack before it drains, so a request created while it drains runs immediately (no lock is held) or goes to a segment of its own operation. At an anchor write, the write's own recalculation requests are added to the segment first; then the pending deliveries run in write order until none is left, including those queued while they run, then the segment's recalculations. Observers therefore see the structural write, then the changes written under the lock, then the derived recalculations, each derived property once with all of its inputs.

**Write order.** Deliveries on a thread follow write order: a write made after another one completed is delivered after it. While a queued delivery is pending (from the write that queued it until a drain ran it and it returned), the delivery of a write that holds no lifecycle lock is queued behind it, so a write that an observer of the anchor write or of a drained change makes is delivered after the changes queued before it, also for the same property. A structural write made then reserves its place before its chain runs, as one under the lock does. Only the anchor write of the innermost segment is delivered at once, before the work queued under its lock, unless it reserved a place behind older deliveries. So the drain of a nested anchor also delivers what an enclosing segment queued before it, but runs only its own segment's recalculations. The recalculation requests of a write that holds no lock still run at once; the derived change they publish is queued behind the pending deliveries like any other write, so it arrives after the queued changes of its other inputs, whose values it already includes.

**Timestamps.** A request caused under the lock (by a write's version change) takes the anchor write's timestamp, so a derived change that a structural write caused carries the timestamp of that write. A request handed over with its own timestamp (by an attach, or by `RecalculateDerivedProperty`) keeps it when it is newer. At a release anchor, which has no write, or for an anchor write that did not land, a request keeps the timestamp of the write that caused it or the one handed over with it, and a request without one takes the time of the drain. A drained request that finds the property owned or an attach in progress follows the rule for every request left there: the newest timestamp wins (see [Timestamps](tracking-derived-properties.md#timestamps)).

**Transactions.** `BeginTransactionAsync` and `CommitAsync` throw while the thread runs a synchronous change callback (`PropertyChangeInterceptor` counts them: Rx observers and per-property subscriptions that run inline, and the `PropertyChanged` handlers of a derived property) or while its deferral count is not 0: it holds a lifecycle lock (lifecycle handlers and events, `TryRunWhileAttached` callbacks, and the hooks of writes made there) or a queued delivery is pending. The changes a write caused under the lock may then still be queued. See [Edge Cases and Limitations](../tracking-transactions.md#edge-cases-and-limitations).

**Exceptions.** Every entry runs, also after one threw. The exception of a delivery belongs to the drain that ran it, also for a delivery that an enclosing segment queued. At an anchor write, the first exception is rethrown from the write after the drain, unless the write itself failed: its exception is in flight and wins, and the drained work's exception is traced. At a release anchor (context attach or detach, `TryRunWhileAttached`, including the context attach of `new Subject(context)`), the first exception is traced, since the operation's own exception may be in flight in the `finally` that drains.

**Cost.** See [Performance Characteristics](tracking-derived-properties.md#performance-characteristics). In addition, a write with consumers reads one thread-static count (the held lifecycle locks plus the pending deliveries) in `PropertyChangeInterceptor` after its chain, and also before it unless its type is a primitive, string or simple value type, and a structural write counts its lock.

## Graph State Changes

The lifecycle reports every change of a subject's graph state and children it makes, listed in [Graph Dependencies](tracking-derived-properties.md#graph-dependencies), so the derived properties that read them are recalculated. On attach, the graph state is reported once, after all of the subject's lifecycle handlers ran and before the subject's properties attach, so a derived property of the subject itself evaluates on the new state. The attach evaluations in a subtree attached with the subject run before that report and are evaluated once more by it (see [Graph Dependencies](tracking-derived-properties.md#graph-dependencies)). A change made under the lifecycle lock queues its recalculation requests in the [post-lock queue](#post-lock-queue) like a write does: they run after the lifecycle operation and take the anchor's timestamp. `RegisteredSubject.AddProperty` outside the lock runs them before it returns.

## Handler Order Around the Descent

`ContextInheritanceHandler` is the handler that walks down into a newly attached subtree. Where a handler sits relative to it decides both the order it sees subjects in and what it can look up. When a handler ahead of it releases the attaching subject or moves it to another parent, the subject inherits no context, or the one of the parent that holds it then. The handlers after it still get the attach, so a subject that a handler ahead of the registry releases stays in the registry.

Take a subtree built first and attached in one assignment:

```csharp
var child = new Node();
var middle = new Node { Child = child };
var top = new Node { Child = middle };

root.Child = top;   // attaches top, middle and child in one go
```

Measured callback order for that one assignment, which depends on the handler's position:

| Handler position | Order it sees |
|---|---|
| Ahead of the descent (`[RunsBefore(typeof(ContextInheritanceHandler))]`) | `top`, `middle`, `child` |
| Behind the descent | `child`, `middle`, `top` |
| The subject's own `ILifecycleHandler` implementation | `child`, `middle`, `top` |

A handler ahead of the descent runs for a subject before that subject's children are visited, so it goes top down. Everything else runs only once the subtree underneath has finished attaching, so it goes deepest first.

`SubjectRegistry` sits ahead of the descent, so it has registered a subject before the descent reaches that subject's children. That holds at every level, which gives a guarantee independent of how the context was composed: **by the time any handler at or behind the registry runs for a subject, every one of its ancestors is already registered.** A handler ordered ahead of the registry is outside that guarantee, for the obvious reason that the registry has not run yet.

```csharp
public void HandleLifecycleChange(SubjectLifecycleChange change)
{
    if (!change.IsContextAttach) return;

    // Called for "child": middle, top and root all resolve here.
    foreach (var parent in change.Subject.GetParents())
    {
        var registered = parent.Property.Subject.TryGetRegisteredSubject();
    }
}
```

(`GetParents()` needs `WithParents()` on the context. Without it the same walk goes over `RegisteredSubject.Parents`, the registry's own parent edges.)

Were the registry behind the descent, `child` would see only part of that chain and `TryGetRegisteredSubject()` would return null for the rest, so a walk would compute a wrong answer rather than fail. Derived getters are exposed to this too, because `DerivedPropertyChangeHandler` evaluates them while the property attaches.

A handler that records something other handlers read during attach therefore has to say so with `[RunsBefore(typeof(ContextInheritanceHandler))]`. Registration order alone is not enough, because an unrelated handler's ordering constraint can move it. `[RunsAfter(typeof(SubjectRegistry))]` is not a substitute: it constrains the handler only against the registry, leaving its position relative to the descent dependent on where it was registered.

`SubjectRegistry` and `ParentTrackingHandler` both carry it, and the registry is additionally ordered ahead of parent tracking. Neither reads the other, so that direction only fixes what a handler placed between them sees; without it, which of the two had already run would depend on how the context was composed. The pre-descent segment therefore resolves the same way for every composition: registry, then parent tracking, then the descent. A handler asking for the slot between the two, with `[RunsAfter(typeof(ParentTrackingHandler))]` and `[RunsBefore(typeof(SubjectRegistry))]` together, now closes a cycle and is rejected when the chain resolves.

There is a second boundary inside attach that the handler ordering cannot cross. A subject's `ILifecycleHandler` chain runs to completion first, and only then do its properties attach, which is where `SubjectRegistry` invokes every `ISubjectPropertyInitializer`. So a lifecycle handler never sees properties an initializer adds to the same subject, at any ordering position. A handler that needs initializer output has to observe `IPropertyLifecycleHandler` instead, ordered with `[RunsAfter(typeof(SubjectRegistry))]` so it resolves behind the registry.

Detach is not the mirror of attach. Below the root of the detached subtree, each ancestor is deregistered further up the descent before the callback reaches a descendant, so the walk stops at the first one and nothing above it is resolvable through the registry either, including ancestors outside the subtree that are still registered. `GetParents()` is not a substitute, because it yields at most the immediate parent there, and only for the subject's own handler or one ordered ahead of `ParentTrackingHandler`. A handler that needs ancestor state on detach has to capture it at attach.

Pinned by `RegistryHandlerOrderTests`, and for the derived-getter path by `RegistryAncestorResolutionTests`. The initializer phase boundary above is measured but not pinned by a test.

## Invariants

After all concurrent `WriteProperty` / `DetachFromProperty` / `AttachSubjectToContext` / `DetachSubjectFromContext` operations complete:

1. **Reachable → Registered**: Every subject reachable from the root through intercepted properties is in `_attachedSubjects`. Properties that are not intercepted, such as non-partial `[Derived]` getters, never attach the subjects they return, so they do not make a subject reachable.
2. **Not reachable → Not registered**: Every subject NOT reachable from the root through intercepted properties is NOT in `_attachedSubjects`. A root whose context a handler of its child removes is attached first and then detached as usual, so that every handler that knows it already as the parent of that child sees it leave. The limitations of a root that is attached already then apply to it as well: a child that a detach handler adds to it stays attached, and a handler that detaches the root and attaches it again inside a write to a property of that root leaves the registry without the children of that property. A known limitation: a root whose attach throws stays in the registry when a child registered it, until the root is attached and detached again. The same holds for the children that a write attached to a root when a handler of one of them detaches that root: they are detached, but the context no longer reaches the registry that has to forget them
3. **`_lastProcessedValues` matches attachment state**: For every attached subject, `_lastProcessedValues` entries exist for all structural properties that have been written or seeded
4. **No dangling entries**: No `_lastProcessedValues` entries exist for detached subjects. A root whose attach threw keeps its entries until it is removed from the context

### Transient inconsistency

Between `next()` and lock acquisition, the backing store and `_attachedSubjects` can temporarily disagree (a new child is in the backing store but not yet attached, or an old child is detached but still in the backing store). This window is invisible through the lifecycle's API (which requires the lock) and resolves when `WriteProperty` completes its locked section.
