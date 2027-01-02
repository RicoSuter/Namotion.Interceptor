using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Services.Lifecycle;

/// <summary>Creates dynamic properties with a constant value.</summary>
internal static class ConstantProperty
{
    public static SubjectPropertyMetadata Create<TValue>(string name, TValue value, params Attribute[] attributes)
        where TValue : class
    {
        // Created once and not with each read.
        Func<IInterceptorSubject, object?> readValue = _ => value;

        return new SubjectPropertyMetadata(
            name,
            typeof(TValue),
            attributes,
            subject => ((IInterceptorExecutor)subject.Context).GetPropertyValue(name, readValue),
            setValue: null,
            isIntercepted: true,
            isDynamic: true);
    }

    public static SubjectPropertyMetadata CreateAttribute<TValue>(string propertyName, string attributeName, TValue value)
        where TValue : class =>
        Create($"{propertyName}@{attributeName}", value, new PropertyAttributeAttribute(propertyName, attributeName));
}
