using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.Wallbox.Tests.Testing;

/// <summary>
/// Runs an action at the next read of a property of the charger, as another thread that runs right at that moment.
/// </summary>
internal sealed class PropertyReadHook : IReadInterceptor
{
    private readonly string _propertyName;
    private Action? _action;

    private PropertyReadHook(string propertyName)
    {
        _propertyName = propertyName;
    }

    public static PropertyReadHook Attach(WallboxCharger charger, string propertyName)
    {
        var hook = new PropertyReadHook(propertyName);
        var context = InterceptorSubjectContext.Create().WithService(() => hook, _ => false);
        ((IInterceptorSubject)charger).Context.AddFallbackContext(context);
        return hook;
    }

    /// <summary>
    /// Runs the action once, before the next read of the property returns its value.
    /// </summary>
    public void RunAtNextRead(Action action) => Volatile.Write(ref _action, action);

    public TProperty ReadProperty<TProperty>(ref PropertyReadContext<TProperty> context, ReadInterceptionDelegate<TProperty> next)
    {
        if (context.Property.Name == _propertyName)
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();
        }

        return next(ref context);
    }
}
