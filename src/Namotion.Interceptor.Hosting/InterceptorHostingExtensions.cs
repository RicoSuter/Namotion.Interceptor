using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Hosting.Handler;

namespace Namotion.Interceptor.Hosting;

/// <summary>Extension methods for attaching and detaching hosted services to and from interceptor subjects.</summary>
public static class InterceptorHostingExtensions
{
    private const string AttachmentsKey = "Namotion.Hosting.HostedServiceAttachments";
    private const string SubjectSlotKey = "Namotion.Hosting.SubjectSlot";
    private const string ActivationKey = "Namotion.Hosting.Activation";

    /// <summary>Gets an immutable snapshot of the hosted service attachments on the subject.</summary>
    public static ImmutableArray<IHostedServiceAttachment> GetHostedServiceAttachments(this IInterceptorSubject subject)
    {
        subject.TryGetHostedServiceAttachments(out var attachments);
        return attachments;
    }

    /// <summary>
    /// Reads the attachments and reports whether the subject has ever carried one, which stays true
    /// after the last attachment has been detached.
    /// </summary>
    /// <remarks>
    /// Lets a context detach skip the liveness clear for almost every subject without skipping it for
    /// one that could still hold an entry. <see cref="RemoveAttachment"/> stores null rather than
    /// removing the key, so the key outlives the attachments. TryGetValue, not GetOrAdd, because this
    /// runs for every subject on every detach and GetOrAdd would insert into every data bag to read it.
    /// </remarks>
    internal static bool TryGetHostedServiceAttachments(
        this IInterceptorSubject subject, out ImmutableArray<IHostedServiceAttachment> attachments)
    {
        if (!subject.Data.TryGetValue((null, AttachmentsKey), out var value))
        {
            attachments = [];
            return false;
        }

        attachments = value is ImmutableArray<IHostedServiceAttachment> stored ? stored : [];
        return true;
    }

    /// <summary>
    /// Attaches a hosted service factory to the subject. The handler invokes the factory when the
    /// subject enters the graph, stops the instance when it leaves, and disposes it as well when it is
    /// disposable, so a re-attach yields a fresh instance. The factory must construct: a factory that
    /// returns the instance it returned last time has that start refused and recorded as a fault on the
    /// attachment rather than run, whether or not that instance was disposable.
    /// </summary>
    public static IHostedServiceAttachment<T> AttachHostedService<T>(
        this IInterceptorSubject subject, Func<T> factory)
        where T : class, IHostedService
        => Attach(subject, factory, openGate: false, out _, out _);

    /// <summary>
    /// Attaches a hosted service factory and waits for the instance to start. Transactional: when the
    /// start faults, the attachment is removed before the exception propagates.
    /// </summary>
    /// <remarks>
    /// The token bounds the wait and not the start, which runs to completion. A wait canceled before
    /// the start faulted leaves the attachment on the subject with its fault recorded. Once the host's
    /// shutdown has begun, the attach is refused: the attachment is removed again and the call throws an
    /// <see cref="OperationCanceledException"/>, at the latest when the shutdown completed.
    /// </remarks>
    public static async Task<IHostedServiceAttachment<T>> AttachHostedServiceAsync<T>(
        this IInterceptorSubject subject, Func<T> factory, CancellationToken cancellationToken)
        where T : class, IHostedService
    {
        var outcome = new HostedServiceStartOutcome();
        var attachment = Attach(subject, factory, openGate: true, out var handler, out var start, outcome);
        if (handler is null)
        {
            // No handler means no context to bound the lifetime, so the factory is stored and nothing runs.
            return attachment;
        }

        if (start is not null)
        {
            await start.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (start is null ? handler.IsShuttingDown : outcome.RefusedByShutdown)
        {
            // Refused, before the enqueue or by the start body, so removed again rather than left for a later host, as a
            // faulted start is.
            RemoveAttachment(subject, attachment);
            attachment.Slot.MarkDetached();
            await handler.CompleteRefusedCallAsync(cancellationToken).ConfigureAwait(false);
        }

        // The start's own outcome rather than Fault, for the reason on StartFault.
        if (attachment.Slot.StartFault is { } fault)
        {
            ReleaseFaultedAttachmentAndThrow(subject, attachment, handler, fault);
        }

        return attachment;
    }

    /// <summary>
    /// Removes an attachment whose awaited start faulted, enqueues its stop and releases the ownership
    /// the attach took, then throws the fault.
    /// </summary>
    [DoesNotReturn]
    private static void ReleaseFaultedAttachmentAndThrow(
        IInterceptorSubject subject, IHostedServiceAttachment attachment, HostedServiceHandler handler, Exception fault)
    {
        // Released rather than only untracked, unlike an explicit detach, and the stop is enqueued
        // rather than awaited: docs/design/hosting-service-ownership.md#a-faulted-awaited-attach-releases-instead.
        var slot = attachment.GetSlot();
        RemoveAttachment(subject, attachment);
        _ = MarkDetachedAndEnqueueStop(subject, slot, handler, out _, CancellationToken.None);
        slot.ReleaseOwnership(handler);

        // Captured rather than rethrown: the fault was raised on the transition thread, and a plain
        // throw overwrites its stack trace with this one, which is the stack a user reads when a
        // failing subject aborts host startup.
        ExceptionDispatchInfo.Throw(fault);
    }

    /// <summary>
    /// Activates the subject's own hosted service: attaches
    /// <see cref="ISubjectHostedServiceFactory.CreateHostedService"/> as a factory attachment, which then
    /// runs while the subject is in a hosting graph like any attachment made with
    /// <see cref="AttachHostedService{T}"/>. Idempotent across explicit and automatic activation: every
    /// call returns the subject's one activation until it is detached explicitly, after which the next
    /// call attaches a fresh one. On the idempotent path <paramref name="serviceProvider"/> is ignored.
    /// </summary>
    /// <remarks>
    /// Must not be called from a hosted service's stop or dispose path, because it attaches a hosted
    /// service: docs/hosting.md#keep-the-dispose-path-out-of-the-lifecycle-lock.
    /// </remarks>
    /// <returns>
    /// The activation's attachment, or null when the subject is not an <see cref="ISubjectHostedServiceFactory"/>.
    /// </returns>
    public static IHostedServiceAttachment? ActivateHostedService(
        this IInterceptorSubject subject, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        if (subject is not ISubjectHostedServiceFactory factory)
        {
            return null;
        }

        // Resolved before the add, for the reason on Attach.
        var handler = subject.Context.TryGetService<HostedServiceHandler>();
        var activation = subject.GetOrAddActivation(factory, serviceProvider, out var published);
        if (published)
        {
            _ = StartPublishedAttachment(subject, activation.Slot, openGate: false, ref handler);
        }

        return activation;
    }

    /// <summary>
    /// Activates and, when <paramref name="handler"/> owns the activation, waits for its start. On a
    /// recorded start fault the activation is removed before the fault propagates, as a faulted
    /// <see cref="AttachHostedServiceAsync{T}"/> does. The caller has opened the handler's gate.
    /// </summary>
    internal static async Task ActivateHostedServiceAsync(
        this IInterceptorSubject subject,
        IServiceProvider serviceProvider,
        HostedServiceHandler handler,
        CancellationToken cancellationToken)
    {
        if (subject.ActivateHostedService(serviceProvider) is not { } activation)
        {
            return;
        }

        var slot = activation.GetSlot();
        if (!ReferenceEquals(slot.Owner, handler))
        {
            return;
        }

        await handler.WaitForQueuedTransitionsAsync(slot, cancellationToken).ConfigureAwait(false);

        // The start's own outcome rather than Fault, for the reason on StartFault.
        if (slot.StartFault is { } fault)
        {
            ReleaseFaultedAttachmentAndThrow(subject, activation, handler, fault);
        }
    }

    /// <summary>
    /// Returns the subject's activation unless it was detached, or publishes a new one created with
    /// <paramref name="serviceProvider"/>, null meaning the provider of the handler that starts it.
    /// <paramref name="published"/> is true for the call that published.
    /// </summary>
    /// <remarks>
    /// The entry's lock is held only around the publish, which takes no other lock and runs no user
    /// code, so the automatic activation inside the lifecycle lock and an explicit one that takes the
    /// lifecycle lock afterwards cannot order the two locks oppositely.
    /// </remarks>
    internal static HostedServiceAttachment<IHostedService> GetOrAddActivation(
        this IInterceptorSubject subject, ISubjectHostedServiceFactory factory, IServiceProvider? serviceProvider, out bool published)
    {
        var entry = (ActivationEntry)subject.Data.GetOrAdd((null, ActivationKey), static _ => new ActivationEntry())!;
        lock (entry.Lock)
        {
            if (entry.Activation is { Slot.IsDetached: false } existing)
            {
                published = false;
                return existing;
            }

            var activation = CreateActivation(factory, serviceProvider);
            PublishAttachment(subject, activation);
            entry.Activation = activation;
            published = true;
            return activation;
        }
    }

    private static HostedServiceAttachment<IHostedService> CreateActivation(
        ISubjectHostedServiceFactory factory, IServiceProvider? serviceProvider)
    {
        // The provider of the slot's current owner, read when the service is created rather than
        // captured: a subject moved into a second host's graph must not get the first host's container.
        HostedServiceSlot? slot = null;
        slot = new HostedServiceSlot(
            () => factory.CreateHostedService(serviceProvider ?? slot?.Owner?.ServiceProvider ?? EmptyServiceProvider.Instance),
            subject: null);

        return new HostedServiceAttachment<IHostedService>(slot);
    }

    private sealed class ActivationEntry
    {
        public Lock Lock { get; } = new();

        public HostedServiceAttachment<IHostedService>? Activation { get; set; }
    }

    /// <summary>
    /// Detaches a hosted service attachment. The instance is stopped, disposed and forgotten, and the
    /// factory is removed, so a later context attach starts nothing.
    /// </summary>
    public static bool DetachHostedService(this IInterceptorSubject subject, IHostedServiceAttachment attachment)
        => Detach(subject, attachment, openGate: false, CancellationToken.None, out _, out _);

    /// <summary>
    /// Detaches a hosted service attachment and waits for the instance to stop and be disposed. The
    /// token is handed to the instance's own <c>StopAsync</c> as well as bounding the wait, so a
    /// canceled token cuts the stop short; the instance is disposed either way.
    /// </summary>
    /// <remarks>
    /// Once the host's shutdown has begun, the detach removes the attachment but leaves the stop to the
    /// shutdown, and the call throws an <see cref="OperationCanceledException"/>, at the latest when the
    /// shutdown completed.
    /// </remarks>
    public static async Task<bool> DetachHostedServiceAsync(
        this IInterceptorSubject subject, IHostedServiceAttachment attachment, CancellationToken cancellationToken)
    {
        if (!Detach(subject, attachment, openGate: true, cancellationToken, out var stop, out var refusingHandler))
        {
            return false;
        }

        if (refusingHandler is not null)
        {
            await refusingHandler.CompleteRefusedCallAsync(cancellationToken).ConfigureAwait(false);
        }

        if (stop is not null)
        {
            await stop.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Waits until the hosted services of the subject have stopped: no handler owns the subject's own
    /// service, when the subject is an <see cref="IHostedService"/>, or any of its attachments, its
    /// activation included, and every transition queued on them up to that point has run. That covers
    /// <c>StoppingAsync</c>, <c>StopAsync</c> and <c>StoppedAsync</c>, the disposal of the instances the
    /// handler created, and a start queued before the call. Completes at once when the subject hosts
    /// nothing or nothing owns its services, and waits for as long as the subject is in a hosting graph.
    /// Creates nothing and takes no ownership. The token bounds the wait only.
    /// </summary>
    /// <remarks>
    /// Covers the attachments on the subject when it is called, so an attachment detached explicitly
    /// before is not waited for; <see cref="DetachHostedServiceAsync"/> waits for that one. Must not be
    /// awaited from the stop path of one of the subject's hosted services, which it would wait for.
    /// </remarks>
    public static Task WaitForHostedServicesStoppedAsync(this IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        // Read from the slots rather than through the handler, which a detached subject's context no
        // longer reaches. Neither read creates a slot or a data entry.
        var subjectWait = subject is IHostedService
            ? subject.TryGetSubjectSlot()?.WaitUntilUnownedAndDrainedAsync()
            : null;

        subject.TryGetHostedServiceAttachments(out var attachments);
        if (attachments.IsEmpty)
        {
            return subjectWait?.WaitAsync(cancellationToken) ?? Task.CompletedTask;
        }

        var waits = new Task[attachments.Length + (subjectWait is null ? 0 : 1)];
        for (var index = 0; index < attachments.Length; index++)
        {
            waits[index] = attachments[index].GetSlot().WaitUntilUnownedAndDrainedAsync();
        }

        if (subjectWait is not null)
        {
            waits[^1] = subjectWait;
        }

        return Task.WhenAll(waits).WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Adds the attachment and, when a handler is reachable, takes ownership and enqueues its start.
    /// <paramref name="start"/> is null when nothing was enqueued.
    /// </summary>
    private static HostedServiceAttachment<T> Attach<T>(
        IInterceptorSubject subject,
        Func<T> factory,
        bool openGate,
        out HostedServiceHandler? handler,
        out Task? start,
        HostedServiceStartOutcome? outcome = null)
        where T : class, IHostedService
    {
        // Resolved before the add and again after it, for the reasons in
        // docs/design/hosting-service-ownership.md#an-attach-and-a-context-entry-are-the-same-two-facts-in-opposite-orders.
        // Nothing ahead of the add may read subject.Data: DataGatedSubject gates on the first read.
        handler = subject.Context.TryGetService<HostedServiceHandler>();
        var attachment = new HostedServiceAttachment<T>(new HostedServiceSlot(factory, subject: null));
        PublishAttachment(subject, attachment);
        start = StartPublishedAttachment(subject, attachment.Slot, openGate, ref handler, outcome);
        return attachment;
    }

    /// <summary>
    /// The second half of an attach, after the add has published: resolves the handler once more when
    /// the lookup before the add found none, then takes ownership and enqueues the start. Returns the
    /// start, or null when nothing was enqueued.
    /// </summary>
    private static Task? StartPublishedAttachment(
        IInterceptorSubject subject,
        HostedServiceSlot slot,
        bool openGate,
        ref HostedServiceHandler? handler,
        HostedServiceStartOutcome? outcome = null)
    {
        handler ??= TryResolveHandlerAfterPublish(subject);
        if (handler is null)
        {
            return null;
        }

        if (openGate)
        {
            handler.OpenGate();
        }

        // Liveness before the take, because the take reads it: a subject that hosted nothing when it
        // entered the graph has no entry, and this is the moment it earns one.
        handler.MarkLiveIfAttached(subject);

        // The liveness read, the ownership take and the enqueue have to be one step, which a caller
        // cannot compose without reopening the window a concurrent context detach slips through.
        return handler.TryTakeOwnershipAndStart(subject, slot, outcome);
    }

    /// <summary>
    /// Removes the attachment and enqueues the stop for its slot. <paramref name="stop"/> is null when the slot has no
    /// owner and no handler is reachable, and when the handler that owns it is shutting down, which then stops it in its
    /// shutdown and is returned as <paramref name="refusingHandler"/>.
    /// </summary>
    private static bool Detach(
        IInterceptorSubject subject,
        IHostedServiceAttachment attachment,
        bool openGate,
        CancellationToken cancellationToken,
        out Task? stop,
        out HostedServiceHandler? refusingHandler)
    {
        // Resolved before the removal, for the reason on Attach. Here the throw would leave the instance
        // running with no stop enqueued and nothing left to reach it through.
        var handler = subject.Context.TryGetService<HostedServiceHandler>();

        if (!RemoveAttachment(subject, attachment))
        {
            stop = null;
            refusingHandler = null;
            return false;
        }

        var slot = attachment.GetSlot();
        stop = MarkDetachedAndEnqueueStop(subject, slot, handler, out var stoppingHandler, cancellationToken);
        stoppingHandler?.DetachEnqueuedTestHook?.Invoke();
        if (stop is null && stoppingHandler is { IsShuttingDown: true })
        {
            // Left tracked, so the shutdown, whose snapshot came after the gate drained, stops it in its phases.
            refusingHandler = stoppingHandler;
            return true;
        }

        refusingHandler = null;
        if (openGate)
        {
            stoppingHandler?.OpenGate();
        }

        // Untracked without releasing, and before a caller awaits the stop so a canceled wait cannot skip it:
        // docs/design/hosting-service-ownership.md#an-explicit-detach-untracks-the-slot-for-the-drain-without-releasing-ownership.
        stoppingHandler?.UntrackForDrain(slot);
        return true;
    }

    /// <summary>
    /// Marks the slot of an attachment already removed from the subject detached and enqueues its
    /// stop on <paramref name="stoppingHandler"/>, the slot's owner or else <paramref name="handler"/>.
    /// Returns the stop, or null without either and while that handler shuts down, which stops the slot in its phases.
    /// </summary>
    private static Task? MarkDetachedAndEnqueueStop(
        IInterceptorSubject subject,
        HostedServiceSlot slot,
        HostedServiceHandler? handler,
        out HostedServiceHandler? stoppingHandler,
        CancellationToken cancellationToken)
    {
        // Marked before the stop is enqueued, and that order is the whole guard: an attach that has
        // published this attachment but not yet enqueued its start either reads the mark and enqueues
        // nothing, or enqueues ahead of the stop below, which then stops and disposes what it created.
        slot.MarkDetached();

        // The owner rather than the caller's lookup: a subject that entered a hosting graph after that
        // lookup had this attachment started by that graph's handler, and only it can stop it. Read after
        // the mark, which refuses every later take, so no owner the read misses can still appear.
        stoppingHandler = slot.Owner ?? handler;

        // A stop enqueued during the shutdown would run ahead of the StoppingAsync of other services. One enqueued just
        // before the shutdown began still can, as a subject that leaves the graph during the shutdown does.
        return stoppingHandler is { IsShuttingDown: false }
            ? stoppingHandler.EnqueueAttachmentStop(subject, slot, cancellationToken)
            : null;
    }

    /// <summary>
    /// Resolves the handler once more for a first lookup that found none, after the add has published.
    /// </summary>
    /// <remarks>
    /// Counts the reachable handlers instead of going through TryGetService, whose throw on two of them
    /// would land after the subject has already been mutated. Two reachable handlers is therefore the
    /// one shape this declines to act on, and every other path on this subject throws on it anyway.
    /// </remarks>
    private static HostedServiceHandler? TryResolveHandlerAfterPublish(IInterceptorSubject subject)
    {
        // The add is a release store, and release does not order it against this later load, so without
        // the fence the two sides miss each other however they are ordered in time. The publishing side
        // needs none: InterceptorSubjectContext.PublishState publishes with an Interlocked.Exchange.
        Interlocked.MemoryBarrier();

        var handlers = subject.Context.GetServices<HostedServiceHandler>();
        return handlers.Length == 1 ? handlers[0] : null;
    }

    /// <summary>Adds a built attachment to the subject's attachments, which is what a context attach reads.</summary>
    /// <remarks>
    /// The caller builds the attachment outside the update delegate, which may run more than once with no
    /// rollback: building it inside can register a slot that loses the swap and is never seen again.
    /// </remarks>
    private static void PublishAttachment(IInterceptorSubject subject, IHostedServiceAttachment attachment)
    {
        subject.Data.AddOrUpdate((null, AttachmentsKey),
            static (_, added) => ImmutableArray.Create(added),
            static (_, value, added) => value is ImmutableArray<IHostedServiceAttachment> attachments
                ? attachments.Add(added)
                : ImmutableArray.Create(added),
            attachment);
    }

    private static bool RemoveAttachment(IInterceptorSubject subject, IHostedServiceAttachment attachment)
    {
        var removed = false;

        // AddOrUpdate's add factory runs when the key is absent, so detaching an attachment this
        // subject never had would insert it and mark the subject "has ever hosted" for life, costing it
        // the detach fast path. Nothing removes the key, so it cannot vanish between the two calls.
        if (!subject.Data.ContainsKey((null, AttachmentsKey)))
        {
            return false;
        }

        subject.Data.AddOrUpdate((null, AttachmentsKey),
            _ => null,
            (_, value) =>
            {
                // Reset on every run: the dictionary re-invokes this delegate when its swap loses, and
                // a rerun that no longer finds the attachment must not report the previous run's find,
                // or two concurrent detaches of one handle both return true.
                removed = false;

                if (value is not ImmutableArray<IHostedServiceAttachment> attachments || !attachments.Contains(attachment))
                {
                    return value;
                }

                removed = true;
                var updated = attachments.Remove(attachment);
                return updated.Length > 0 ? updated : null;
            });

        // Deliberately leaves liveness alone: clearing it here would retroactively cancel a start
        // ordered ahead of this detach. The context detach ends the entry instead.
        return removed;
    }

    /// <summary>Gets the subject's own slot, creating it on first use.</summary>
    /// <remarks>
    /// Extends <see cref="IHostedService"/> rather than taking one, so a subject slot cannot exist on
    /// a subject that is not one. A context detach relies on that, using the type test in place of a
    /// second data lookup.
    /// </remarks>
    internal static HostedServiceSlot GetOrAddSubjectSlot(this IHostedService hostedService)
    {
        var subject = (IInterceptorSubject)hostedService;

        // Read first: every re-attach comes through here, and building the slot ahead of the
        // GetOrAdd throws it away again on all of them.
        if (subject.Data.TryGetValue((null, SubjectSlotKey), out var existing) && existing is HostedServiceSlot found)
        {
            return found;
        }

        // The value overload: a factory closure is a display class allocated at the top of the method,
        // so the fast path above would allocate on every call.
        var slot = new HostedServiceSlot(factory: null, subject: hostedService);
        var stored = subject.Data.GetOrAdd((null, SubjectSlotKey), slot);
        return stored as HostedServiceSlot ?? slot;
    }

    internal static HostedServiceSlot? TryGetSubjectSlot(this IInterceptorSubject subject)
        => subject.Data.TryGetValue((null, SubjectSlotKey), out var value) ? value as HostedServiceSlot : null;
}
