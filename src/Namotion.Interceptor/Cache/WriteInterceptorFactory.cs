using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Interceptor.Cache;

internal static class WriteInterceptorFactory<TProperty>
{
    public static WriteAction<TProperty> Create(ImmutableArray<IWriteInterceptor> interceptors)
    {
        if (interceptors.Length == 0)
        {
            return static (ref context, innerWriteValue) => Write(ref context, innerWriteValue);
        }

        var chain = new WriteInterceptorChain<TProperty>(
            interceptors,
            static (ref context, innerWriteValue) =>
            {
                Write(ref context, innerWriteValue);
                return context.NewValue;
            }
        );
        return chain.Execute;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Write(ref PropertyWriteContext<TProperty> context, Action<IInterceptorSubject, TProperty> innerWriteValue)
    {
        // Hoisted: innerWriteValue is opaque to the JIT, so a second read of the property
        // reference could not be folded into the first (PropertyReference advises this).
        var property = context.Property;
        var subject = property.Subject;

        // A property without backing storage, a derived setter, has nothing of its own to store, and each write
        // inside it locks the subject it writes. Holding this subject's lock around it would nest the lock of every
        // subject it writes, and of every derived property that write recalculates and publishes, inside this one,
        // so two such setters on two subjects would deadlock. Only the commit needs the lock. One lock statement for
        // both cases keeps a single inlined copy of the commit in the terminal.
        var hasNoBackingStorage = context.HasNoBackingStorage;
        if (hasNoBackingStorage)
        {
            innerWriteValue(subject, context.NewValue);
        }

        lock (subject.SyncRoot)
        {
            if (!hasNoBackingStorage)
            {
                innerWriteValue(subject, context.NewValue);
            }

            Commit(ref context, property, subject);
        }
    }

    /// <summary>
    /// Marks the write as committed and labels it with the subject's next revision. Must run under the subject's SyncRoot.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Commit(ref PropertyWriteContext<TProperty> context, in PropertyReference property, IInterceptorSubject subject)
    {
        context.IsWritten = true;
        // Plain increment, no Interlocked: the caller holds the subject's SyncRoot and the executor belongs to that
        // subject, so the increment is exclusive. Both halves are only conventions here, so both are asserted. A
        // mismatched executor or a missing lock would let concurrent writers share or skip revisions, silently and
        // undetectably.
        Debug.Assert(Monitor.IsEntered(subject.SyncRoot),
            "The terminal must hold the subject's SyncRoot: the plain increment relies on it.");
        Debug.Assert(ReferenceEquals(context.Executor.Subject, subject),
            "The context's executor must own the subject being locked: the plain increment relies on that pairing.");
        context.Revision = ++context.Executor.Revision;
        // Before FinalizeOrigin, which demotes a stamped origin to Local when a hook changed
        // the value. That demotion is right for publishing and wrong here: the write still
        // came from the source, and counting it as local would let it discard a local write
        // that had already committed.
        var isFromSource = context.Origin.Kind == ChangeOriginKind.FromSource;

        context.FinalizeOrigin();
        var raw = context.WriteTimestampRaw;
        property.SetWriteState(raw > 0 ? raw : 0, context.Revision, isFromSource);
    }
}
