using Namotion.Interceptor.Interceptors;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>Runs an action once, right before the next write of the property with the name reaches the property.</summary>
internal sealed class PropertyWriteHook(string propertyName) : IWriteInterceptor
{
    private Action? _action;

    /// <summary>Sets the action for the next write.</summary>
    public void RunBeforeNextWrite(Action action) => Volatile.Write(ref _action, action);

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        if (context.Property.Name == propertyName)
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();
        }

        next(ref context);
    }
}
