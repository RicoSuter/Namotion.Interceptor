using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>Runs a callback on the writing thread after each matching write, as a synchronous observer does.</summary>
internal sealed class WriteObserver(Func<PropertyReference, bool> predicate) : IWriteInterceptor
{
    private volatile Action? _written;

    /// <summary>Sets the callback.</summary>
    public Action? Written
    {
        get => _written;
        set => _written = value;
    }

    /// <inheritdoc />
    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        next(ref context);
        if (predicate(context.Property))
        {
            Written?.Invoke();
        }
    }
}
