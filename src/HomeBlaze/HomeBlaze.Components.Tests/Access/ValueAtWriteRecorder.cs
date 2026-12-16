using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// Records a value of the subject each time one of its properties is written, such as the secret a device holds when its
/// host address is written. Adds itself to the context of the subject. Linked into the test projects of devices with
/// edit dialogs, as <see cref="WidgetAccessTestBase"/> is.
/// </summary>
public sealed class ValueAtWriteRecorder<TSubject> : IWriteInterceptor
    where TSubject : class, IInterceptorSubject
{
    private readonly string _propertyName;
    private readonly Func<TSubject, string?> _getValue;

    public ValueAtWriteRecorder(TSubject subject, string propertyName, Func<TSubject, string?> getValue)
    {
        _propertyName = propertyName;
        _getValue = getValue;
        subject.Context.AddService<IWriteInterceptor>(this);
    }

    /// <summary>Gets the value at each write of the property, in order.</summary>
    public List<string?> Values { get; } = [];

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        next(ref context);
        if (context.Property.Subject is TSubject subject && context.Property.Name == _propertyName)
        {
            Values.Add(_getValue(subject));
        }
    }
}
