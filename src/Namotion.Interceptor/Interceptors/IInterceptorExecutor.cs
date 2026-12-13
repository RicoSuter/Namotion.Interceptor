namespace Namotion.Interceptor.Interceptors;

// TODO: Get rid of the executor (IInterceptorExecutor/InterceptorExecutor) completely.
// The Execute* methods are already gone from IInterceptorSubjectContext; this layer is the
// remaining step.
public interface IInterceptorExecutor : IInterceptorSubjectContext
{
    /// <summary>
    /// Gets a property value through the interceptor chain.
    /// </summary>
    /// <param name="propertyName">The name of the property to read.</param>
    /// <param name="readValue">A delegate that reads the backing field value from the subject.</param>
    TProperty GetPropertyValue<TProperty>(string propertyName, Func<IInterceptorSubject, TProperty> readValue);

    /// <summary>
    /// Gets the value of a derived property, which has no backing storage of its own, through the interceptor chain.
    /// Unlike <see cref="GetPropertyValue{TProperty}"/>, <paramref name="readValue"/> runs without the subject's lock,
    /// like the getter of a <c>[Derived]</c> property of a generated subject.
    /// </summary>
    /// <param name="propertyName">The name of the property to read.</param>
    /// <param name="readValue">A delegate that computes the value; state it reads besides intercepted properties must be synchronized by the delegate.</param>
    TProperty GetDerivedPropertyValue<TProperty>(string propertyName, Func<IInterceptorSubject, TProperty> readValue);

    /// <summary>
    /// Sets a property value through the interceptor chain with the current value already known.
    /// </summary>
    /// <param name="propertyName">The name of the property to write.</param>
    /// <param name="newValue">The new value to set.</param>
    /// <param name="currentValue">The current value of the property.</param>
    /// <param name="writeValue">A delegate that writes the new value to the backing field.</param>
    /// <returns>True if the value was written; false if the write was suppressed by an interceptor.</returns>
    bool SetPropertyValue<TProperty>(string propertyName, TProperty newValue, TProperty currentValue, Action<IInterceptorSubject, TProperty> writeValue);

    /// <summary>
    /// Sets the value of a derived property, which has no backing storage of its own, through the interceptor chain.
    /// Unlike <see cref="SetPropertyValue{TProperty}"/>, <paramref name="writeValue"/> runs without the subject's lock,
    /// like the setter of a <c>[Derived]</c> property of a generated subject; the commit revision and write state are still recorded under it.
    /// </summary>
    /// <param name="propertyName">The name of the property to write.</param>
    /// <param name="newValue">The new value to set.</param>
    /// <param name="currentValue">The current value of the property.</param>
    /// <param name="writeValue">A delegate that writes the new value, usually to other properties; state it writes besides intercepted properties must be synchronized by the delegate.</param>
    /// <returns>True if the value was written; false if the write was suppressed by an interceptor.</returns>
    bool SetDerivedPropertyValue<TProperty>(string propertyName, TProperty newValue, TProperty currentValue, Action<IInterceptorSubject, TProperty> writeValue);

    /// <summary>
    /// Invokes a method through the interceptor chain.
    /// </summary>
    /// <param name="methodName">The name of the method to invoke.</param>
    /// <param name="parameters">The method parameters.</param>
    /// <param name="invokeMethod">A delegate that performs the actual method invocation on the subject.</param>
    /// <returns>The return value of the method invocation.</returns>
    object? InvokeMethod(string methodName, object?[] parameters, Func<IInterceptorSubject, object?[], object?> invokeMethod);
}