using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.Wallbox.Tests.Testing;

/// <summary>
/// Fails every write of a property of the charger with an <see cref="InvalidOperationException"/>, before or after the value is stored.
/// </summary>
internal sealed class FailingPropertyWrite : IWriteInterceptor
{
    private readonly string _propertyName;
    private readonly bool _failsAfterStore;

    private FailingPropertyWrite(string propertyName, bool failsAfterStore)
    {
        _propertyName = propertyName;
        _failsAfterStore = failsAfterStore;
    }

    public static void Attach(WallboxCharger charger, string propertyName, bool failsAfterStore)
    {
        var failure = new FailingPropertyWrite(propertyName, failsAfterStore);
        var context = InterceptorSubjectContext.Create().WithService(() => failure, _ => false);
        ((IInterceptorSubject)charger).Context.AddFallbackContext(context);
    }

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        if (context.Property.Name != _propertyName)
        {
            next(ref context);
            return;
        }

        if (_failsAfterStore)
        {
            next(ref context);
        }

        throw new InvalidOperationException($"The write of {_propertyName} failed.");
    }
}
