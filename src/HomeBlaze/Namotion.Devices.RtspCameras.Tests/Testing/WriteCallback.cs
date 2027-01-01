using Namotion.Interceptor.Interceptors;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>Runs something once within the next write of a property.</summary>
internal sealed class WriteCallback : IWriteInterceptor
{
    private Action? _next;

    public void RunWithinNextWrite(Action action) => Volatile.Write(ref _next, action);

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        Interlocked.Exchange(ref _next, null)?.Invoke();
        next(ref context);
    }
}
