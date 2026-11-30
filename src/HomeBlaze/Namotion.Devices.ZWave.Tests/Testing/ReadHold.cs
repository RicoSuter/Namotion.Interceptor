using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>
/// Holds the first read of a property by the thread that called <see cref="Arm"/> once it has the value, until the test
/// releases it, so that the thread continues with a value that the test has made stale.
/// </summary>
internal sealed class ReadHold(Func<PropertyReference, bool> predicate) : IReadInterceptor
{
    private int _armedThreadId;

    /// <summary>Gets a task that completes once the held read has its value.</summary>
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the gate that releases the held read.</summary>
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Holds the next matching read of the calling thread.</summary>
    public void Arm() => Volatile.Write(ref _armedThreadId, Environment.CurrentManagedThreadId);

    /// <inheritdoc />
    public TProperty ReadProperty<TProperty>(ref PropertyReadContext<TProperty> context, ReadInterceptionDelegate<TProperty> next)
    {
        var value = next(ref context);
        if (Volatile.Read(ref _armedThreadId) == Environment.CurrentManagedThreadId && predicate(context.Property))
        {
            Volatile.Write(ref _armedThreadId, 0);
            Entered.SetResult();
            Release.Task.Wait(TestTimeouts.Default);
        }

        return value;
    }
}
