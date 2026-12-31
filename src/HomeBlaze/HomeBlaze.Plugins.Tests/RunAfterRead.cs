using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace HomeBlaze.Plugins.Tests;

/// <summary>Runs an action once, right after the value of one of two properties was read.</summary>
internal sealed class RunAfterRead(string propertyName, string otherPropertyName, Action action) : IReadInterceptor
{
    private Action? _action = action;

    public TProperty ReadProperty<TProperty>(ref PropertyReadContext<TProperty> context, ReadInterceptionDelegate<TProperty> next)
    {
        var value = next(ref context);
        if (context.Property.Name == propertyName || context.Property.Name == otherPropertyName)
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();
        }

        return value;
    }
}
