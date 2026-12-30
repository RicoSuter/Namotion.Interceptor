# OPC UA client loader: why the load works the way it does

Maintainer notes for the address space loader in `src/Namotion.Interceptor.OpcUa/Client/Loading/`. Consumer-facing behavior is in [OPC UA Client](../connectors-opcua-client.md); this covers the reasoning behind it, which is not recoverable from the code.

The moving parts are `OpcUaSubjectLoader` (the pipeline), `OpcUaAttributeLoader` (the attribute rounds), `OpcUaLoadContext` (per-load state, staging and commit) and `OpcUaSessionExtensions` (the batched browse and read primitives).

## Discovery runs on attached subjects

A load could in principle build a detached object graph and hand it to the model at the end. It does not, because almost everything the loader does per node needs the registry's `RegisteredSubject`, and the registry only knows attached subjects.

- The mapper resolves a browse reference to a property against `RegisteredSubject`, so an unregistered subject has no properties to map to.
- A dynamic property is created with `RegisteredSubject.AddProperty` and a dynamic attribute with `RegisteredSubjectProperty.AddAttribute`. There is no off-graph equivalent.
- Attribute matching reads `RegisteredSubjectProperty.Attributes`, which is registry state as well.

The secondary reason is reuse. `RegisteredSubjectProperty.Children` is written only by `SubjectRegistry`, and the loader reads it to bind an existing child subject rather than constructing a new one, both for single references and for collection and dictionary elements. Discovering off-graph would silently lose that reuse and rebuild the subtree on every load.

So a newly constructed subject is attached to its discovering parent's context by `OpcUaLoadContext.RegisterStagedSubject` before it is browsed, and that link is what the rollback path has to undo.

Lifecycle handlers see this order. The attach of a new subject is reported during discovery, with `IsContextAttach` set, `Property` null and `ReferenceCount` 0, because no property holds the subject yet. The property reference is reported separately, when the commit binds it. The subjects of a load that fails are attached and detached again without ever having been in the model.

## Staging is keyed to the discovering parent

`RegisterStagedSubject` adds the immediate parent's context as a fallback context, not the root context. `ContextInheritanceHandler` swaps that link for a remaining parent's context when the discovering parent releases the subject, and removes it when the last reference goes away, so nothing is left behind, also for a subject reachable under two parents. The handler adds no link of its own for a staged subject, because its add is gated on the subject not already being context-attached, which staging has already made true.

Re-keying the link to the parent that finally binds the subject was implemented and rejected. Staging-parent keying is what keeps the fallback chain acyclic. In an address space where two subjects reference each other, re-keying makes each one's context delegate to the other's, and the next context resolution throws the delegation cycle error from `InterceptorSubjectContext`. `OpcUaSubjectLoaderTests.WhenAddressSpaceHasCycle_ThenLoaderTerminatesWithoutInfiniteRecursion` is the test that catches it.

## A subject of the model can lose its services in a cyclic graph

A subject inherits the services, the registry among them, through the context of one of its parents. When that parent releases it, `ContextInheritanceHandler` picks another parent, without knowing whether the root still reaches that one. In a cyclic address space whose references changed, it can be a parent that only a cycle outside of the model still holds. The subject then stays attached and in the model, but reaches the registry no more: a write to it bypasses the lifecycle, and a load skips it and everything below it. No detach is reported, so its claims stay.

`OpcUaLoadContext` links such a subject to the context of the root subject. It does so when the load reuses the subject, before and after a write of the commit to a subject without services, and once after the last binding. The context of the root is used because the one of a parent can lead back to the subject, which is the cycle described above. The link is removed when the last property in the same graph releases the subject, which does not happen while a cycle holds it. Only a subject that its property still holds is linked, so one that the application detached stays detached. A write by the application to a subject while it has no services is repaired in part only: the link makes the lifecycle read the properties of the subject again, so the subjects that the write added to it become known. The ones that it removed stay registered, and what the application changed below other subjects without services stays unknown.

Looking for such subjects takes a pass over all reused ones. The commit makes one for a write to a subject without services, and then records every reused and new subject that still has none, because it is not in the model any more. A write to a recorded subject costs no further pass. Otherwise a large subtree that the application removes during a load would cost a pass for each of its bindings.

The lifecycle does not see what the commit writes to a recorded subject. The application, or a later binding, can add such a subject to the model again, and a new subject below it would then stay unknown, also to later loads, because the property already holds it. A commit after which a recorded subject has services again is therefore rolled back and the load repeated. Only a change by the application during the load leads to this, so it does not repeat for a model that is quiet. Without such a write the commit succeeds, and a subject that was removed and added again is not monitored until the next load, because its detach released its claims. A subject stays recorded until the end of the commit, so one that gets its services back and loses them again leads to a repeat as well if it ends with them.

The load is repeated only once, also when a shared subject was detached with the parent that found it. A handler of the application that reacts to each load in the same way would otherwise keep the client from ever connecting. The commit of the repeat is kept with a warning that names the nodes, because their subjects and the ones below them may stay unmonitored. A shared subject is then linked to the root through the other parent that holds it. The subjects below one that was removed and added again can stay unregistered after a kept commit, also for later loads, for the reason above. A successful commit makes the next change repeat its load again. Only that resets it, however long ago the load failed.

The rollback gives an attached subject without services the ones of the graph before it restores a property, whether the subject is in the model or not. One that is detached already gets none, because that would attach it. A new subject whose parent was released first would otherwise keep what it holds registered.

For a subject that a cycle has cut off, repeating the load, or loading into new subjects, were considered instead. A repeated load starts from the same model and fails in the same way, and new subjects would replace instances that the application holds.

## An existing subject stands for one node

A reference keeps its subject and a collection reuses its subjects by position, whatever node is behind them now. When a node that two properties share is replaced at one of them, both still hold the same subject. `OpcUaLoadContext.TryReuseSubject` therefore reuses a subject for the first node only, and the other property gets the subject of its own node. Otherwise the second node would not be loaded, and the model would show the values of the first one in its place.

## The commit order is load-bearing

`Commit` applies claims before bindings, so an observer that sees a new child appear finds that child's leaves already source-owned, and applies bindings deepest level first, so a subject becomes reachable from the root only once its own subtree is bound. Neither order is an implementation detail to be reversed.

A binding is computed from the children that discovery read, which can be long before the commit. `Commit` therefore compares the property with the value it had before that read and skips the binding when the application has set another one. The comparison and the write are not atomic: the lifecycle lock cannot span them, because interceptors and observers of the write run application code, and it would not help either, since a property is written before the lifecycle lock is taken. What remains is a write of the application within that single property write. A detach of the parent within it leaves a subject that the load created in the registry until that subject is attached again.

There is a second window at the start, because a write stores its value before it waits for the lifecycle lock to update the registered children. For a reference, `PrepareSubjectReferenceAsync` sees that the value is not the registered child and queues no binding. For a collection or dictionary it would have to compare all items, so a load that reads the value within this window still replaces it.

The one mutation that cannot be deferred is the creation of dynamic properties and attributes, because the registry has to hand back the property that is then browsed and monitored.

## Rollback sheds what nothing references

`OpcUaLoadContext.Dispose` keeps a reference count guard even though deferring the bindings means a staged subject normally has no references left on the failure path. Removing the link from a subject that a property still points at would break a graph invariant rather than restore one: the subject would be evicted from the registry while the model still referenced it, the next load would reuse it from `RegisteredSubjectProperty.Children` without re-staging it, and the loader would then skip it as unregistered, leaving the subtree unmonitored for good.

The same applies after a commit, which leaves a staged subject unreferenced when the application detached its discovering parent or set the property it was meant for during the load. A subject whose discovering parent was detached, by the application or by `Dispose` itself, no longer reaches the registry through that parent, so removing the link would leave it registered for good. `Dispose` links it to a context with the services that the root subject reached when the load started, and detaches it through that. The order in which it walks the staged subjects therefore does not matter, and it also works when the application detached the root subject itself or an ancestor of it. Shedding the staged subjects when the root is detached, while the graph is still reachable, was considered instead. It needs a subscription and a lock around the staged subjects, and leaves the ones that the load stages afterwards.

A staged subject of a detached parent must not be bound to another parent that refers to the same node either: it is still attached through the dead link, so the binding would not attach it, and it would stay unregistered in the model. `Commit` throws in that case, and the repeated load no longer sees the detached parent.

A load whose root subject is not attached ends without a commit and without an error. An error would let the source retry the load for as long as the root stays detached. A detach during the commit cannot be prevented, so the rest of the bindings can still be written into the detached graph. Their subjects are shed as well, so they are attached and registered anew when the root is attached again.

The reference count is checked under the lifecycle lock that also covers the removal, since the application can attach a staged subject again at any time once it was bound.

## A detach never waits for a load

`OpcUaSubjectClientSource.RemoveItemsForSubject` runs from the subject-detach callback, which the lifecycle interceptor raises while holding its lock. A load needs that lock for every write to the model, so a detach that waited for a load would deadlock: with the load on another thread, or with itself when a load's own binding or rollback detaches a subject. While blocked it would also stall every other attach and detach in the process.

Instead the load takes the lifecycle lock for each short step a detach must not interleave with. Claiming a property (`OpcUaLoadContext.Commit`), adding a dynamic property or attribute (`OpcUaLoadContext.TryAddProperty`) and tracking a monitored item (`OpcUaSubjectClientSource.RunWhileClaimed`) each check under that lock that the subject is still attached, or the property still claimed. A detach therefore either comes first, and the step does nothing, or comes second, and undoes the step.

Being attached is not enough for a staged subject. When its discovering parent is detached, it stays attached itself but reaches the registry no more, so the first two also require the registration.

Notifications are not held back while subscriptions are being set up, because an untracked item is ignored anyway, and dropping them would lose the `BadNodeIdUnknown` report of a node that the server deletes meanwhile.

## Batch sizes follow the answers of the server

A batch starts at the operation limit of the server and is browsed or read again in batches of at most half the size when the server rejects it. The continuation-point quota is not used to cap a browse batch, because most nodes fit in one page and need no point, so the cap cost more calls than the occasional split.

When a batch needs more continuation points than the quota allows, the server refuses the surplus nodes with `BadNoContinuationPoints`, or it evicts its oldest points, which fails their BrowseNext with `BadContinuationPointInvalid`. In both cases `BrowseInBatchesAsync` browses only these nodes again, after it has followed the points of the other nodes to the end, so that the retry has the whole quota. A single node is not retried that way, since one node cannot exceed a quota, and its status aborts the load as transient. Both statuses stay in the load-retry list for that case.

A server can also return fewer results than requested without reporting a limit. The nodes without a result then go into the next batch, and a response without any result aborts the load.

Only `BadTooManyOperations` is about the number of nodes alone, so only then is the lower size kept, in the `OperationLimits` of the session, where value reads and the SDK use it as well. The size of a message depends on the nodes in it and says nothing about the next batch. A timeout does not shrink the batch: it aborts the load, which is retried with the same sizes.

## A load has no limit of its own

Every reference list is read to its last page and every chain of attributes to its last level, because a limit would leave out nodes that the server does have. A subject and, below one variable, an attribute node are followed once, so cycles and nodes that share their children end by themselves. A server that never stops returning continuation points keeps the load running until the source is stopped or the session is lost, since every request observes the cancellation token. The references it returns meanwhile stay in memory.

## Two status predicates, not one

`OpcUaStatusCodeClassifier` answers two different questions, and many codes answer them oppositely, which is why one shared list does not work.

`IsRecoverableWithinSession` asks whether a status can recover without a new session, and backs the subscribe and write paths. Most bad statuses are recoverable there, including `BadUserAccessDenied`, `BadNotReadable` and `BadNotImplemented`, because role permissions and the `AccessLevel` attribute are mutable server-side, so a monitored item can start succeeding mid-session and has to be kept for retry rather than dropped. `BadSecurityModeInsufficient` is permanent, because it is bound to the secure channel's message security mode, which only a new channel can change, and a reconnect re-attempts everything anyway.

`ThrowIfLoadMustRetry` asks whether the load must abort and retry, and backs the browse and read paths. Aborting retries the whole address space, so it is reserved for an allow-list of statuses about the session, the connection or the server as a whole. Every other bad status describes one node or a device behind it and is skipped. A deny-list cannot work here: a gateway reports an offline device with codes such as `BadNoCommunication` or `BadOutOfService` that can last for hours, and treating those as retryable would hold back the whole address space behind one device.

A request that fails as a whole throws a `ServiceResultException`, and one of the loader itself always aborts the load. For one from an override of the type resolver, `IsLoadRetryException` decides. It adds `BadSecurityChecksFailed`, `BadRequestInterrupted` and `BadTcpInternalError` to the allow-list, which the client stack throws for a lost connection, the first one for a failed write to the socket.

`BadNotConnected` is on neither list, although the client stack throws it for a channel that is not open. In the result of a node it describes that node, and helpers of the SDK such as `ReadValueAsync` throw the status of a node as a `ServiceResultException`, so an override cannot tell the two apart. Aborting would repeat the load for as long as one device behind a gateway is offline. Little is lost, because a channel that is not open also fails the next request of the load or the creation of the subscriptions, which aborts. Only a load that has nothing else to browse or monitor ends without an error.

## Data types are not resolved through the node cache of the session

A DataType that is not a built-in type is resolved by following its supertypes. `TypeInfo.GetBuiltInTypeAsync` does that through the node cache of the session, which logs every failed request, a lost connection and a cancellation included, and reports the type as unknown. A load would leave out the variable and commit, and nothing would add it before the source is started again. `OpcUaTypeResolver` therefore browses the supertypes itself, where a failed request aborts the load. It asks for the distinct types of a batch together, one call per level of supertypes, where the node cache needs a read and a browse per type.

The node cache is asked only for a type to which the server has answered without a supertype, because an application can load the standard types into it for a server that does not expose them. A failure that the cache hides there loses nothing, since the server has already answered.
