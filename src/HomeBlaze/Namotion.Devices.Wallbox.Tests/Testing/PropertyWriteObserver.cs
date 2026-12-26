using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.Wallbox.Tests.Testing;

/// <summary>
/// Runs an action after every write of a property of a subject, on the thread that writes it.
/// </summary>
internal sealed class PropertyWriteObserver : IWriteInterceptor
{
    private readonly Action<string> _afterWrite;

    private PropertyWriteObserver(Action<string> afterWrite)
    {
        _afterWrite = afterWrite;
    }

    /// <summary>
    /// Runs the action with the name of the property after every write of a property of the subject.
    /// </summary>
    public static void Attach(IInterceptorSubject subject, Action<string> afterWrite)
    {
        var observer = new PropertyWriteObserver(afterWrite);
        var context = InterceptorSubjectContext.Create().WithService(() => observer, _ => false);
        subject.Context.AddFallbackContext(context);
    }

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        next(ref context);
        _afterWrite(context.Property.Name);
    }
}
