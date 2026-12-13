using System.Collections.Immutable;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Interceptor.Cache;

internal static class ReadInterceptorFactory<TProperty>
{
    public static ReadFunc<TProperty> Create(ImmutableArray<IReadInterceptor> interceptors)
    {
        // Reads lock like writes, so a value wider than atomic access cannot tear. A property without backing
        // storage, a derived getter, has nothing to tear, and each read inside it locks the subject it reads.
        // Holding this subject's lock around it would nest the lock of every subject it reads inside this one,
        // so two derived properties of two subjects that read each other would deadlock. Static lambdas, not
        // method groups: a delegate over a static method is invoked through a shuffle thunk.
        if (interceptors.Length == 0)
        {
            return static (ref PropertyReadContext<TProperty> context, Func<IInterceptorSubject, TProperty> innerReadValue) =>
            {
                if (context.HasNoBackingStorage)
                {
                    return innerReadValue(context.Property.Subject);
                }

                lock (context.Property.Subject.SyncRoot)
                {
                    return innerReadValue(context.Property.Subject);
                }
            };
        }

        var chain = new ReadInterceptorChain<TProperty>(
            interceptors,
            static (ref context, innerReadValue) =>
            {
                if (context.HasNoBackingStorage)
                {
                    return innerReadValue(context.Property.Subject);
                }

                lock (context.Property.Subject.SyncRoot)
                {
                    return innerReadValue(context.Property.Subject);
                }
            });
        return chain.Execute;
    }
}
