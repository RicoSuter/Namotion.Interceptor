namespace Namotion.Interceptor.Registry;

/// <summary>
/// Runs the getter or setter of a dynamic derived property with its subject's lock released, like a generated derived
/// getter and setter, which never run under it. Called from the delegates passed to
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
    public static object? GetValue(IInterceptorSubject subject, Func<IInterceptorSubject, object?> getValue)
    {
        var syncRoot = subject.SyncRoot;
        Monitor.Exit(syncRoot);
        try
        {
            return getValue(subject);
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
