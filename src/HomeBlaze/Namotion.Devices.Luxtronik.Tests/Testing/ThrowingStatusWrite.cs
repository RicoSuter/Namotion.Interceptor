using HomeBlaze.Abstractions;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.Luxtronik.Tests.Testing;

/// <summary>Fails the first write that moves the status of the heat pump to <see cref="ServiceStatus.Error"/>.</summary>
internal sealed class ThrowingStatusWrite : IWriteInterceptor
{
    public const string Message = "The status write failed.";

    private int _hasThrown;

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        if (context.Property.Name == nameof(LuxtronikHeatPump.Status) &&
            context.NewValue is ServiceStatus.Error &&
            Interlocked.Exchange(ref _hasThrown, 1) == 0)
        {
            throw new InvalidOperationException(Message);
        }

        next(ref context);
    }
}
