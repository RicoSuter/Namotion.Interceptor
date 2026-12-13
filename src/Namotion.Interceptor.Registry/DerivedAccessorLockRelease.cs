namespace Namotion.Interceptor.Registry;

/// <summary>
/// Runs the getter or setter of a dynamic derived property after releasing the hold of its subject's lock that the read
/// or write terminal took, so it runs without the lock unless the caller already holds it, like a generated
/// <c>[Derived]</c> getter or setter. Called from the delegates passed to
/// <see cref="Interceptors.IInterceptorExecutor.GetPropertyValue{TProperty}"/> and
/// <see cref="Interceptors.IInterceptorExecutor.SetPropertyValue{TProperty}"/>, which run them under one enter of
/// <c>lock (subject.SyncRoot)</c>.
/// </summary>
/// <remarks>
/// A derived getter or setter accesses other subjects and takes their locks. Under its own subject's lock, two
/// subjects whose derived properties access each other would take the two locks in opposite orders and deadlock.
/// The lock is taken again before the delegate returns, so the terminal still commits a write under it.
/// </remarks>
internal static class DerivedAccessorLockRelease
{
    public static object? GetValue(IInterceptorSubject subject, DerivedGetterReentrancyGuard getter)
    {
        var syncRoot = subject.SyncRoot;
        Monitor.Exit(syncRoot);
        try
        {
            return getter.GetValue(subject);
        }
        finally
        {
            Monitor.Enter(syncRoot);
        }
    }

    public static void SetValue(IInterceptorSubject subject, object? value, Action<IInterceptorSubject, object?> setValue)
    {
        var syncRoot = subject.SyncRoot;
        Monitor.Exit(syncRoot);
        try
        {
            setValue(subject, value);
        }
        finally
        {
            Monitor.Enter(syncRoot);
        }
    }
}
