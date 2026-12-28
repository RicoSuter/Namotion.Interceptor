using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.Wallbox.Tests.Testing;

/// <summary>
/// Runs an action before or after the next write of a property of the charger, on the thread that writes it.
/// </summary>
internal sealed class PropertyWriteHook : IWriteInterceptor
{
    private readonly string _propertyName;
    private Action? _action;
    private Action? _actionBefore;

    private PropertyWriteHook(string propertyName)
    {
        _propertyName = propertyName;
    }

    public static PropertyWriteHook Attach(WallboxCharger charger, string propertyName)
    {
        var hook = new PropertyWriteHook(propertyName);
        var context = InterceptorSubjectContext.Create().WithService(() => hook, _ => false);
        ((IInterceptorSubject)charger).Context.AddFallbackContext(context);
        return hook;
    }

    /// <summary>
    /// Runs the action once, after the next write of the property has stored the value and before the write returns.
    /// </summary>
    public void RunAfterNextWrite(Action action) => Volatile.Write(ref _action, action);

    /// <summary>
    /// Runs the action once, at the next write of the property that passed its changing hook, before the value is stored.
    /// </summary>
    public void RunBeforeNextWrite(Action action) => Volatile.Write(ref _actionBefore, action);

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        if (context.Property.Name == _propertyName)
        {
            Interlocked.Exchange(ref _actionBefore, null)?.Invoke();
        }

        next(ref context);

        if (context.Property.Name == _propertyName)
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();
        }
    }
}
